using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>
/// What the record engine needs of a database besides the tables of the models: the adopted tables and their views, and the check of what the data sources,
/// actions, rules and rollups name, so a misspelled field is reported at start, not when a user opens the page.
/// </summary>
public static class RecordSchemaApplier
{
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("RecordSchemaApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        if (!db.Database.IsSqlServer()) { log?.LogInformation("Record types: skipped, the database is not SQL Server."); return problems; }
        var store = services.GetRequiredService<IDefinitionStore>();
        var models = await new RecordTypeRegistry(store).ModelsAsync(ct);
        problems.AddRange(await ResolveAsync(db, models, services.GetService<EntityCatalog>(), ct));
        problems.AddRange(await OldRecordTypes.UnconvertedAsync(store, () => HiddenTypesAsync(db, ct), ct));
        if (models.Count == 0) return problems;
        foreach (var adopted in models.Where(m => m.Adopt is not null)) await ViewAsync(db, adopted, problems, ct);
        problems.AddRange(await CheckUsagesAsync(store, models, ct, () => HiddenTypesAsync(db, ct)));
        // the settings and counted models of the save rules exist and have the names the rules use
        var typesByKey = models.ToDictionary(t => t.Key, StringComparer.Ordinal);
        problems.AddRange(models.SelectMany(t => RecordRules.Problems(t, typesByKey)));
        problems.AddRange(models.SelectMany(t => LookupTargets.Problems(t, typesByKey)));   // the labels and conditions of the lookups and link lists
        problems.AddRange(models.SelectMany(t => RecordRowAccess.Problems(t, typesByKey)));   // the member models of exists
        problems.AddRange(models.SelectMany(t => RecordTrees.Problems(t)));   // a tree lookup points to its own model
        problems.AddRange(models.SelectMany(t => RecordRollups.Problems(t, typesByKey)));   // their child models exist and point back
        log?.LogInformation("Record types: {Types} read.", models.Count);
        foreach (var p in problems) log?.Log(InstallNote.Is(p) ? LogLevel.Information : LogLevel.Error, "Record types: {Problem}", p);
        return problems;
    }

    /// <summary>
    /// what the engines keep in memory of the EF model: every start does this, also one with nothing to install (it writes nothing). Returns how many adopted
    /// models it resolved, for the report.
    /// </summary>
    public static async Task<string?> StartAsync(IServiceProvider services, ILogger log, CancellationToken ct = default)
    {
        var models = (await new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>()).ModelsAsync(ct)).Where(m => m.Adopt is not null).ToList();
        var problems = await ResolveAsync(services.GetRequiredService<PEMSDbContext>(), models, services.GetService<EntityCatalog>(), ct);
        foreach (var problem in problems) log.Log(InstallNote.Is(problem) ? LogLevel.Information : LogLevel.Error, "Record types: {Problem}", problem);
        return $"{models.Count} adopted model(s), {problems.Count} problem(s)";
    }

    /// <summary>The entities an exists of a where may name, and the dbo table and columns of every adopted model, from the EF metadata of its catalog entity
    /// .</summary>
    private static async Task<List<string>> ResolveAsync(PEMSDbContext db, IReadOnlyList<RecordType> models, EntityCatalog? catalog, CancellationToken ct)
    {
        RecordWhere.UseModel(db.Model);
        if (catalog is null) return [];
        var noTable = await AdoptedTables.NoTableAsync(db, models, catalog, ct);
        // the models' own columns the old tables have; a field whose column is not there yet waits. Asked only when a model has such a field
        var present = db.Database.IsSqlServer() && models.Any(m => m.Adopt is { } a && m.Fields.Any(f => a.IsOwn(f.Name)))
            ? (await RecordDb.RowsAsync(db, OwnColumns, [], ["column"], ct)).Select(r => (string)r["column"]!).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;
        var problems = new List<string>();
        foreach (var model in models)
        {
            IReadOnlyList<string> found = noTable.Contains(model.Key)
                ? [$"model {model.Key}: adopt: no table of this database: {string.Join(", ", noTable[model.Key])}."]
                : ModelAdoptions.Register(model, catalog, db.Model, present);
            if (found.Count > 0) ModelAdoptions.Forget(model.Key);
            problems.AddRange(found);
        }
        return problems;
    }

    private const string OwnColumns = "SELECT QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name) + N'.' + QUOTENAME(c.name) FROM sys.columns c "
        + "INNER JOIN sys.tables t ON t.object_id = c.object_id WHERE c.name LIKE N'x-%';";

    /// <summary>
    /// reads the adopted tables again after the schema of the models changed (an install, a publish or an undo): a new column is read and written at once, a
    /// changed column map too, and the view of a model over two tables is made again where it changed.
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

    /// <summary>The view a table-per-type adoption reads, made again by every install (CREATE OR ALTER), so a changed column map is followed.</summary>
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

    /// <summary>The old record types of every published model, those of a module that is switched off too, which the definition store does not show.</summary>
    private static async Task<IReadOnlySet<string>> HiddenTypesAsync(PEMSDbContext db, CancellationToken ct)
        => (await db.Definitions.AsNoTracking().Where(d => d.Kind == SlugKinds.Model && d.PublishedVersion != null).Select(d => d.PublishedVersion!.PayloadJson)
            .ToListAsync(ct))
            .Select(p => JsonNode.Parse(p)?["model"]).Where(m => Str(m?["origin"]?["kind"]) != DerivedDataSources.RecordTypeKind)
            .Select(m => Str(m?["legacy"]?["recordType"])).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>The record names used by data sources and actions (steps included) that the record types do not have.</summary>
    /// <param name="hidden">The record types of models the store does not show (<see cref="HiddenTypesAsync"/>), asked when a name is unknown: what names one
    /// is a note, not a problem.</param>
    public static async Task<IReadOnlyList<string>> CheckUsagesAsync(IDefinitionStore store, IReadOnlyList<RecordType> types, CancellationToken ct,
        Func<Task<IReadOnlySet<string>>>? hidden = null)
    {
        IReadOnlySet<string>? closed = null;
        var byKey = types.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var d in await store.ListPublishedAsync("data-source", "core", ct))
            if (JsonNode.Parse(d.PayloadJson) is JsonObject root && Str(root["provider"]) is "record" or "record-options" or "record-aggregate")
                problems.AddRange(Usage($"data-source {d.Key}", ParameterSettings.Checked(root)["parameters"] as JsonObject, byKey));
        foreach (var d in await store.ListPublishedAsync("action", "core", ct))
        {
            if (JsonNode.Parse(d.PayloadJson) is not JsonObject root) continue;
            // an override of a conventional action is checked against the record type its key names
            if (Str(root["kind"]) == ActionConventions.Kind)
            {
                if (!ActionConventions.TryParse(d.Key, out var typeKey, out var verb))
                    { problems.Add($"action {d.Key}: an action of kind convention has a key {{recordType}}-{{create|edit|update|toggle|delete}} or "
                        + $"{{module}}.{{model}}.{{create|edit|update|toggle|delete}}."); continue; }
                var overrides = (root["parameters"] as JsonObject)?.DeepClone() as JsonObject ?? [];
                // the key of a record type that is a model now
                var named = byKey.ContainsKey(typeKey) ? typeKey : (await ConvertedKeys.ModelOfRecordTypeAsync(store, typeKey, ct))?.Key ?? typeKey;
                overrides["recordType"] = named;
                root = new JsonObject { ["handler"] = ActionConventions.HandlerOf(verb), ["parameters"] = overrides };
            }
            root = ParameterSettings.Checked(root);
            var steps = new List<JsonObject> { root };
            if ((root["parameters"] as JsonObject)?["steps"] is JsonArray s) steps.AddRange(s.OfType<JsonObject>());
            foreach (var step in steps)
                // record.bulk names no record type of its own
                if (Str(step["handler"]) is { } h && h.StartsWith("record.", StringComparison.Ordinal) && h != RecordBulkAction.HandlerKey)
                {
                    if (hidden is not null && Str((step["parameters"] as JsonObject)?["recordType"]) is { } named && !byKey.ContainsKey(named)
                        && (closed ??= await hidden()).Contains(named))
                    {
                        problems.Add(InstallNote.Kept($"action {d.Key}: '{named}' belongs to a module that is switched off, so the action does nothing."));
                        continue;
                    }
                    problems.AddRange(Usage($"action {d.Key}", step["parameters"] as JsonObject, byKey));
                    if (NotApplicable(h, step["parameters"] as JsonObject, byKey) is { } notApplicable)
                        problems.Add($"action {d.Key}: {notApplicable}");
                    problems.AddRange(SourceUsage($"action {d.Key}", step["parameters"] as JsonObject, byKey));
                }
        }
        return problems;
    }

    /// <summary>
    /// why the handler <paramref name="handler"/> does not apply to the record type its parameters name (not-applicable): <c>record.toggle</c> of the active
    /// switch and <c>record.delete</c> with <c>deactivate</c> on a model whose adopted table has no active column; null when it applies.
    /// </summary>
    public static string? NotApplicable(string handler, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        if (Str(parameters?["recordType"]) is not { } key || !types.TryGetValue(key, out var type) || !ModelAdoptions.LacksActive(type)) return null;
        var switchesOff = handler == "record.toggle" && (Str(parameters!["field"]) ?? "is-active") == "is-active"
            || handler == "record.delete" && On(parameters!["deactivate"]);
        return switchesOff ? $"not-applicable: {handler} cannot switch off a record of {type.Key}, whose table has no active column (\"is-active\": null)."
            : null;
    }

    public static IEnumerable<string> Usage(string where, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        // a step that reads several models or none (record.measure); the handler tells at publish when it needs one
        if (Str(parameters?["recordType"]) is not { } key) yield break;
        if (!types.TryGetValue(key, out var type)) { yield return $"{where}: the record type '{key}' does not exist."; yield break; }
        var names = new List<string>();
        names.AddRange(EntityJson.Names(parameters!["fields"]));
        // lookup.property names the lookup
        names.AddRange(EntityJson.Names(parameters["search"]).Select(n => RecordGridProvider.LabelSort(n)?.Lookup ?? n));
        // transient: a column of the file that is no field
        names.AddRange(EntityJson.Names(parameters["required"]).Except(EntityJson.Names(parameters["transient"])));
        if (parameters["rowsFrom"] is JsonObject rowsFrom) names.AddRange(EntityJson.Names(rowsFrom["columns"]));
        if (Str(parameters[RecordChoicesOf.Model]) is { } asked)   // the field is one of that model
        {
            if (types.TryGetValue(asked, out var chooser) && chooser.Field(Str(parameters[RecordChoicesOf.Field])) is not { Type: "lookup" })
                yield return $"{where}: '{Str(parameters[RecordChoicesOf.Field])}' is not a lookup of {asked}.";
        }
        else if (Str(parameters["field"]) is { } single) names.Add(single);
        // a template names its fields
        if (Str(parameters["value"]) is { } value) names.AddRange(RecordLookups.Names(value));
        if (Str(parameters["label"]) is { } label && !RecordReadColumns.Added(parameters).Contains(label))   // not a column the source adds itself
        {
            names.AddRange(RecordOptionLabels.Own(label));
            foreach (var problem in RecordOptionLabels.Problems(where, label, type, types)) yield return problem;
        }
        names.AddRange(OptionInputs.Order(parameters["order"]).Select(o => o.Field));
        if (parameters["exclude"] is JsonObject excluded)
            names.AddRange(RecordWhere.FieldNames(new JsonObject { [RecordWhere.NotExists] = excluded.DeepClone() }));
        names.AddRange(RecordAggregateProvider.GroupNames(parameters["groupBy"]));   // one or two group fields
        names.AddRange(EntityJson.Names(parameters["filterable"]));
        if (parameters["tree"] is JsonObject tree) foreach (var k in new[] { "parent", "label" }) if (Str(tree[k]) is { } n) names.Add(n);
        if (parameters["map"] is JsonObject map) names.AddRange(map.Select(m => Str(m.Value) ?? ""));
        if (parameters["defaults"] is JsonObject defaults) names.AddRange(defaults.Select(x => x.Key));
        names.AddRange(RecordWhere.FieldNames(parameters["where"] as JsonObject));   // the own fields a where reads ($or, exists, a path)
        if (parameters["unique"] is JsonArray unique)
            foreach (var u in unique.OfType<JsonObject>()) names.AddRange(EntityJson.Names(u["fields"]).Concat(EntityJson.Names(u["against"])));
        if (parameters["measures"] is JsonArray measures) foreach (var m in measures.OfType<JsonObject>()) if (Str(m["field"]) is { } f) names.Add(f);
        foreach (var n in names.Distinct(StringComparer.Ordinal))
            if (RecordFields.Of(type, n) is null) yield return $"{where}: '{n}' is not a field of the record type {type.Key}.";
        // the child of each count
        foreach (var problem in RecordReadColumns.Problems(where, parameters, type, types)) yield return problem;
    }

    /// <summary>The names record.createFrom reads from its source record type (the keys of map, where, match, and order).</summary>
    public static IEnumerable<string> SourceUsage(string where, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        if (parameters?["source"] is not JsonObject source) yield break;
        var key = Str(source["recordType"]);
        if (key is null || !types.TryGetValue(key, out var type)) { yield return $"{where}: the source record type '{key}' does not exist."; yield break; }
        var names = new List<string>();
        if (parameters["map"] is JsonObject map) names.AddRange(map.Select(m => m.Key));
        if (source["match"] is JsonObject matched) names.AddRange(matched.Select(x => x.Key));
        names.AddRange(RecordWhere.FieldNames(source["where"] as JsonObject));
        if (Str(source["order"]) is { } order) names.Add(order);
        foreach (var n in names.Distinct(StringComparer.Ordinal))
            if (RecordFields.Of(type, n) is null) yield return $"{where}: '{n}' is not a field of the source record type {type.Key}.";
    }
}
