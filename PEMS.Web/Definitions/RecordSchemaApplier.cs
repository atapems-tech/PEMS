using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>
/// The schema of the record types (SCRUM-38, ADR-0017 point 4): after the system definitions are shipped, every published record type gets its table in schema <c>mod</c> and every field its column.
/// Additive only: a missing table is created, a missing column is added; a removed field stays, a changed type or size is reported and waits for the schema-change planner (#13). Nothing is ever dropped
/// or altered. Then the data sources and actions that name a record type are checked against it, so a misspelled field is reported at start, not when a user opens the page.
/// </summary>
public static class RecordSchemaApplier
{
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("RecordSchemaApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        if (!db.Database.IsSqlServer()) { log?.LogInformation("Record types: skipped, the database is not SQL Server."); return problems; }
        var registry = new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>());
        var types = await registry.AllAsync(ct);
        // SCRUM-1260: the models [m].[x] (their tables are the model schema applier's) join the rules and rollups checks
        var models = await registry.ModelsAsync(ct);
        var catalog = services.GetService<EntityCatalog>();
        problems.AddRange(await ResolveAsync(db, models, catalog, ct));
        if (types.Count == 0 && models.Count == 0) return problems;
        var all = types.Concat(models).ToList();
        foreach (var adopted in models.Where(m => m.Adopt is not null)) await ViewAsync(db, adopted, problems, ct);
        await RecordDb.ExecuteAsync(db, RecordSql.EnsureSchema, [], ct);
        // SCRUM-1270 (recovery): the record types whose table a model took over (its legacy); a table of theirs that is gone (moved) is not made again, empty, while one is still published
        var takenOver = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct))
            if (ModelTable.From(d)?.Legacy is { } legacy) takenOver.TryAdd(legacy.RecordType, d.Key);
        var created = 0;
        var added = new List<(RecordType Type, RecordField Field)>();
        foreach (var type in types)
        {
            try { if (await TableAsync(db, type, takenOver, added, problems, ct)) created++; }
            catch (DbException ex) { problems.Add($"record-type {type.Key}: {ex.Message}"); }
        }
        // SCRUM-1258: a data source or action may name a model m.x
        problems.AddRange(await CheckUsagesAsync(services.GetRequiredService<IDefinitionStore>(), all, ct, () => HiddenTypesAsync(db, ct)));
        // SCRUM-1006: a lookup to a platform entity names an entity of the catalog with a whole-number key; SCRUM-1302 (E1-A9 part a): a model's too, and its targetLabel is readable; SCRUM-1080: the targets of the link lists
        if (catalog is not null) problems.AddRange(all.SelectMany(t => RecordEntityLookups.Problems(t, catalog).Concat(RecordLinkTargets.Problems(t, catalog))));
        // SCRUM-1007: the settings and counted record types of the save rules exist and have the names the rules use
        var typesByKey = all.ToDictionary(t => t.Key, StringComparer.Ordinal);   // SCRUM-1260: a rule or rollup may name a model, a model's a record type
        problems.AddRange(all.SelectMany(t => RecordRules.Problems(t, typesByKey)));
        problems.AddRange(all.SelectMany(t => RecordRowAccess.Problems(t, typesByKey)));   // SCRUM-1302 (E1-A2): the member models of exists
        problems.AddRange(all.SelectMany(t => RecordTrees.Problems(t)));   // SCRUM-1302 (A11): a tree lookup points to its own model
        // SCRUM-35: the child record types of the rollup fields exist and point back; a rollup column just added is worked out for the rows the table has
        problems.AddRange(all.SelectMany(t => RecordRollups.Problems(t, typesByKey)));
        foreach (var rollups in added.Where(a => a.Field.Rollup is not null).GroupBy(a => a.Type))
        {
            try { await RecordRollups.RecomputeAsync(db, rollups.Key, rollups.Select(a => a.Field.Name).ToList(), typesByKey, ct); }
            catch (DbException ex) { problems.Add($"record-type {rollups.Key.Key}: the rollup fields could not be worked out: {ex.Message}"); }
        }
        log?.LogInformation("Record types: {Types} read, {Created} tables created, {Added} columns added.", types.Count, created, added.Count);
        foreach (var p in problems) log?.Log(InstallNote.Is(p) ? LogLevel.Information : LogLevel.Error, "Record types: {Problem}", p);
        return problems;
    }

    /// <summary>
    /// SCRUM-1397: what the engines keep in memory of the EF model: every start does this, also one with nothing to install (it writes nothing). Returns how many adopted models it resolved, for the report.
    /// </summary>
    public static async Task<string?> StartAsync(IServiceProvider services, ILogger log, CancellationToken ct = default)
    {
        var models = (await new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>()).ModelsAsync(ct)).Where(m => m.Adopt is not null).ToList();
        var problems = await ResolveAsync(services.GetRequiredService<PEMSDbContext>(), models, services.GetService<EntityCatalog>(), ct);
        foreach (var problem in problems) log.Log(InstallNote.Is(problem) ? LogLevel.Information : LogLevel.Error, "Record types: {Problem}", problem);
        return $"{models.Count} adopted model(s), {problems.Count} problem(s)";
    }

    /// <summary>The entities an exists of a where may name (SCRUM-1250, P8), and the dbo table and columns of every adopted model, from the EF metadata of its catalog entity (SCRUM-1302, A7).</summary>
    private static async Task<List<string>> ResolveAsync(PEMSDbContext db, IReadOnlyList<RecordType> models, EntityCatalog? catalog, CancellationToken ct)
    {
        RecordWhere.UseModel(db.Model);
        if (catalog is null) return [];
        var noTable = await AdoptedTables.NoTableAsync(db, models, catalog, ct);   // SCRUM-1398
        // SCRUM-1418: the models' own columns the old tables have; a field whose column is not there yet waits. Asked only when a model has such a field
        var present = db.Database.IsSqlServer() && models.Any(m => m.Adopt is { } a && m.Fields.Any(f => a.IsOwn(f.Name)))
            ? (await RecordDb.RowsAsync(db, OwnColumns, [], ["column"], ct)).Select(r => (string)r["column"]!).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        var problems = new List<string>();
        foreach (var model in models)
        {
            IReadOnlyList<string> found = noTable.Contains(model.Key) ? [$"model {model.Key}: adopt: no table of this database: {string.Join(", ", noTable[model.Key])}."]
                : ModelAdoptions.Register(model, catalog, db.Model, present);
            if (found.Count > 0) ModelAdoptions.Forget(model.Key);
            problems.AddRange(found);
        }
        return problems;
    }

    private const string OwnColumns = "SELECT QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name) + N'.' + QUOTENAME(c.name) FROM sys.columns c INNER JOIN sys.tables t ON t.object_id = c.object_id WHERE c.name LIKE N'x-%';";

    /// <summary>
    /// SCRUM-1418: reads the adopted tables again after the schema of the models changed (an install, a publish or an undo): a new column is read and written at once, a changed column map too, and the
    /// view of a model over two tables is made again where it changed.
    /// </summary>
    public static async Task<IReadOnlyList<string>> AdoptAgainAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) return [];
        static string? View(RecordType type) => ModelAdoptions.TableOf(type.Key) is { Parts: not null } split ? ModelAdoptions.ViewSql(split) : null;
        var models = (await new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>()).ModelsAsync(ct)).Where(m => m.Adopt is not null).ToList();
        var before = models.ToDictionary(m => m.Key, View, StringComparer.Ordinal);
        var problems = await ResolveAsync(db, models, services.GetService<EntityCatalog>(), ct);
        foreach (var changed in models.Where(m => View(m) != before[m.Key])) await ViewAsync(db, changed, problems, ct);
        return problems;
    }

    /// <summary>SCRUM-1250 (P1): the view a table-per-type adoption reads, made again by every install (CREATE OR ALTER), so a changed column map is followed.</summary>
    private static async Task ViewAsync(PEMSDbContext db, RecordType adopted, List<string> problems, CancellationToken ct)
    {
        if (ModelAdoptions.TableOf(adopted.Key) is not { Parts: not null } split) return;
        try
        {
            await RecordDb.ExecuteAsync(db, ModelSql.EnsureSchema(adopted.Module!), [], ct);
            await RecordDb.ExecuteAsync(db, ModelAdoptions.ViewSql(split), [], ct);
        }
        catch (DbException ex) { problems.Add($"model {adopted.Key}: adopt: the view over the two tables could not be made: {ex.Message}"); }
    }

    /// <summary>Makes the table of a record type (true), or adds the columns it does not have yet (told in <paramref name="added"/> one by one, so a later failure loses none).</summary>
    private static async Task<bool> TableAsync(PEMSDbContext db, RecordType type, Dictionary<string, string> takenOver, List<(RecordType Type, RecordField Field)> added, List<string> problems, CancellationToken ct)
    {
        var table = $"{RecordSql.Schema}.{type.Table}";
        if (await RecordDb.CountAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [table], ct) != 1)
        {
            if (takenOver.TryGetValue(type.Key, out var model))
            {
                problems.Add($"record-type {type.Key}: the model {model} took over its table; it is not made again. Retire the record type (its module now runs on models).");
                return false;
            }
            await RecordDb.ExecuteAsync(db, RecordSql.CreateTable(type), [], ct);
            await RecordDb.ExecuteAsync(db, RecordSql.CreateRecordKeyIndex(type), [], ct);
            return true;
        }
        static int Number(object? value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);
        var columns = await RecordDb.RowsAsync(db, RecordSql.Columns.Replace("@table", "@p0"), [table], ["name", "type", "max", "precision", "scale"], ct);
        var declared = columns.ToDictionary(c => (string)c["name"]!, c => RecordSql.Declared((string)c["type"]!, Number(c["max"]), Number(c["precision"]), Number(c["scale"])), StringComparer.OrdinalIgnoreCase);
        foreach (var field in type.Fields)
            if (!declared.TryGetValue(field.Name, out var existing))
            {
                await RecordDb.ExecuteAsync(db, RecordSql.AddColumn(type, field), [], ct);
                added.Add((type, field));
            }
            else if (!string.Equals(existing, field.SqlType, StringComparison.OrdinalIgnoreCase))
                problems.Add(InstallNote.Kept($"record-type {type.Key}: the column '{field.Name}' is {existing}, the definition says {field.SqlType}; it is kept as it is until the schema-change planner moves it."));
        return false;
    }

    /// <summary>SCRUM-1420: the old record types of every published model, those of a module that is switched off too, which the definition store does not show.</summary>
    private static async Task<IReadOnlySet<string>> HiddenTypesAsync(PEMSDbContext db, CancellationToken ct)
        => (await db.Definitions.AsNoTracking().Where(d => d.Kind == SlugKinds.Model && d.PublishedVersion != null).Select(d => d.PublishedVersion!.PayloadJson).ToListAsync(ct))
            .Select(p => EntityJson.Str(JsonNode.Parse(p)?["model"]?["legacy"]?["recordType"])).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>The record names used by data sources and actions (steps included) that the record types do not have.</summary>
    /// <param name="hidden">The record types of models the store does not show (<see cref="HiddenTypesAsync"/>), asked when a name is unknown: what names one is a note, not a problem.</param>
    public static async Task<IReadOnlyList<string>> CheckUsagesAsync(IDefinitionStore store, IReadOnlyList<RecordType> types, CancellationToken ct, Func<Task<IReadOnlySet<string>>>? hidden = null)
    {
        IReadOnlySet<string>? closed = null;
        var byKey = types.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var d in await store.ListPublishedAsync("data-source", "core", ct))
            if (JsonNode.Parse(d.PayloadJson) is JsonObject root && EntityJson.Str(root["provider"]) is "record" or "record-options" or "record-aggregate")
                problems.AddRange(Usage($"data-source {d.Key}", ParameterSettings.Checked(root)["parameters"] as JsonObject, byKey));
        foreach (var d in await store.ListPublishedAsync("action", "core", ct))
        {
            if (JsonNode.Parse(d.PayloadJson) is not JsonObject root) continue;
            // SCRUM-1236: an override of a conventional action is checked against the record type its key names
            if (EntityJson.Str(root["kind"]) == ActionConventions.Kind)
            {
                if (!ActionConventions.TryParse(d.Key, out var typeKey, out var verb)) { problems.Add($"action {d.Key}: an action of kind convention has a key {{recordType}}-{{create|edit|update|toggle|delete}} or {{module}}.{{model}}.{{create|edit|update|toggle|delete}}."); continue; }
                var overrides = (root["parameters"] as JsonObject)?.DeepClone() as JsonObject ?? [];
                // SCRUM-1420: the key of a record type that is a model now
                var named = byKey.ContainsKey(typeKey) ? typeKey : (await ConvertedKeys.ModelOfRecordTypeAsync(store, typeKey, ct))?.Key ?? typeKey;
                overrides["recordType"] = named;
                root = new JsonObject { ["handler"] = ActionConventions.HandlerOf(verb), ["parameters"] = overrides };
            }
            root = ParameterSettings.Checked(root);
            var steps = new List<JsonObject> { root };
            if ((root["parameters"] as JsonObject)?["steps"] is JsonArray s) steps.AddRange(s.OfType<JsonObject>());
            foreach (var step in steps)
                if (EntityJson.Str(step["handler"]) is { } h && h.StartsWith("record.", StringComparison.Ordinal) && h != RecordBulkAction.HandlerKey)   // SCRUM-1250: record.bulk names no record type of its own
                {
                    if (hidden is not null && EntityJson.Str((step["parameters"] as JsonObject)?["recordType"]) is { } named && !byKey.ContainsKey(named) && (closed ??= await hidden()).Contains(named))
                    {
                        problems.Add(InstallNote.Kept($"action {d.Key}: '{named}' belongs to a module that is switched off, so the action does nothing."));
                        continue;
                    }
                    problems.AddRange(Usage($"action {d.Key}", step["parameters"] as JsonObject, byKey));
                    if (NotApplicable(h, step["parameters"] as JsonObject, byKey) is { } notApplicable)   // SCRUM-1250 (P2)
                        problems.Add($"action {d.Key}: {notApplicable}");
                    problems.AddRange(SourceUsage($"action {d.Key}", step["parameters"] as JsonObject, byKey));   // SCRUM-1004
                }
        }
        return problems;
    }

    /// <summary>
    /// SCRUM-1250 (P2): why the handler <paramref name="handler"/> does not apply to the record type its parameters name (not-applicable): <c>record.toggle</c> of the active switch and
    /// <c>record.delete</c> with <c>deactivate</c> on a model whose adopted table has no active column; null when it applies.
    /// </summary>
    public static string? NotApplicable(string handler, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        if (EntityJson.Str(parameters?["recordType"]) is not { } key || !types.TryGetValue(key, out var type) || !ModelAdoptions.LacksActive(type)) return null;
        var switchesOff = handler == "record.toggle" && (EntityJson.Str(parameters!["field"]) ?? "is-active") == "is-active"
            || handler == "record.delete" && On(parameters!["deactivate"]);
        return switchesOff ? $"not-applicable: {handler} cannot switch off a record of {type.Key}, whose table has no active column (\"is-active\": null)." : null;
    }

    public static IEnumerable<string> Usage(string where, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        // a step that reads several models or none (record.measure); the handler tells at publish when it needs one
        if (EntityJson.Str(parameters?["recordType"]) is not { } key) yield break;
        if (!types.TryGetValue(key, out var type)) { yield return $"{where}: the record type '{key}' does not exist."; yield break; }
        var names = new List<string>();
        names.AddRange(EntityJson.Names(parameters!["fields"]));
        // SCRUM-1250 (G5): lookup.property names the lookup
        names.AddRange(EntityJson.Names(parameters["search"]).Select(n => RecordGridProvider.LabelSort(n)?.Lookup ?? n));
        // transient: a column of the file that is no field
        names.AddRange(EntityJson.Names(parameters["required"]).Except(EntityJson.Names(parameters["transient"])));
        if (parameters["rowsFrom"] is JsonObject rowsFrom) names.AddRange(EntityJson.Names(rowsFrom["columns"]));   // SCRUM-1250 (G7)
        if (EntityJson.Str(parameters[RecordChoicesOf.Model]) is { } asked)   // SCRUM-1398: the field is one of that model
        {
            if (types.TryGetValue(asked, out var chooser) && chooser.Field(EntityJson.Str(parameters[RecordChoicesOf.Field])) is not { Type: "lookup" })
                yield return $"{where}: '{EntityJson.Str(parameters[RecordChoicesOf.Field])}' is not a lookup of {asked}.";
        }
        else if (EntityJson.Str(parameters["field"]) is { } single) names.Add(single);
        // SCRUM-1250 (wave 2, P7): a template names its fields
        if (EntityJson.Str(parameters["value"]) is { } value) names.AddRange(RecordLookups.Names(value));
        if (EntityJson.Str(parameters["label"]) is { } label && !RecordReadColumns.Added(parameters).Contains(label))   // not a column the source adds itself
        {
            names.AddRange(RecordOptionLabels.Own(label));
            foreach (var problem in RecordOptionLabels.Problems(where, label, type, types)) yield return problem;
        }
        names.AddRange(OptionInputs.Order(parameters["order"]).Select(o => o.Field));
        if (parameters["exclude"] is JsonObject excluded) names.AddRange(RecordWhere.FieldNames(new JsonObject { [RecordWhere.NotExists] = excluded.DeepClone() }));
        names.AddRange(RecordAggregateProvider.GroupNames(parameters["groupBy"]));   // SCRUM-1009: one or two group fields
        names.AddRange(EntityJson.Names(parameters["filterable"]));   // SCRUM-1204
        if (parameters["tree"] is JsonObject tree) foreach (var k in new[] { "parent", "label" }) if (EntityJson.Str(tree[k]) is { } n) names.Add(n);   // SCRUM-1034
        if (parameters["map"] is JsonObject map) names.AddRange(map.Select(m => EntityJson.Str(m.Value) ?? ""));
        if (parameters["defaults"] is JsonObject defaults) names.AddRange(defaults.Select(x => x.Key));
        names.AddRange(RecordWhere.FieldNames(parameters["where"] as JsonObject));   // SCRUM-1250 (P8): the own fields a where reads ($or, exists, a path)
        if (parameters["unique"] is JsonArray unique) foreach (var u in unique.OfType<JsonObject>()) names.AddRange(EntityJson.Names(u["fields"]).Concat(EntityJson.Names(u["against"])));
        if (parameters["measures"] is JsonArray measures) foreach (var m in measures.OfType<JsonObject>()) if (EntityJson.Str(m["field"]) is { } f) names.Add(f);
        foreach (var n in names.Distinct(StringComparer.Ordinal))
            if (RecordFields.Of(type, n) is null) yield return $"{where}: '{n}' is not a field of the record type {type.Key}.";
        // SCRUM-1250 (wave 2, P5): the child of each count
        foreach (var problem in RecordReadColumns.Problems(where, parameters, type, types)) yield return problem;
    }

    /// <summary>SCRUM-1004: the names record.createFrom reads from its source record type (the keys of map, where, match, and order).</summary>
    public static IEnumerable<string> SourceUsage(string where, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        if (parameters?["source"] is not JsonObject source) yield break;
        var key = EntityJson.Str(source["recordType"]);
        if (key is null || !types.TryGetValue(key, out var type)) { yield return $"{where}: the source record type '{key}' does not exist."; yield break; }
        var names = new List<string>();
        if (parameters["map"] is JsonObject map) names.AddRange(map.Select(m => m.Key));
        if (source["match"] is JsonObject matched) names.AddRange(matched.Select(x => x.Key));
        names.AddRange(RecordWhere.FieldNames(source["where"] as JsonObject));   // SCRUM-1250 (P8)
        if (EntityJson.Str(source["order"]) is { } order) names.Add(order);
        foreach (var n in names.Distinct(StringComparer.Ordinal))
            if (RecordFields.Of(type, n) is null) yield return $"{where}: '{n}' is not a field of the source record type {type.Key}.";
    }
}
