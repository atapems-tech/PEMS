using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1252 (W1-A of SCRUM-1250, design §3.4 schema rule, §3.4c, §3.4d): the general schema applier. Every module has its own SQL schema named by its slug, every model its table
// [module-slug].[model-slug], every field its column [field-slug]; the system columns are slugs too. Every identifier comes from a valid slug and is bracketed. Additive only: a schema, a table,
// a nullable column, an index, a wider column. Narrowing or a type change makes a new column beside the old one, and only where the definition says what becomes of the values (storage.changed,
// FieldChange, FieldRetype); a drop is never done. Every change is written to [admin].[schema-ledger]. The record types of schema mod (RecordSchemaApplier) are not touched.
// SCRUM-1418: in the table a model adopts, only the model's own columns [x-slug] are added and changed; no old column is renamed, altered or dropped (compiled classes read them).

/// <summary>
/// Applies the models to the database (SQL Server only): the schema of each module that has models (or that is named), then each model's table, columns and indexes, as the planner says.
/// Runs at start and after a migrator package (<see cref="ModuleDataAppliers"/>), and when a module or a model is published (<see cref="ModelSchemaOnPublish"/>). Every change, applied or
/// failed, is written to <c>[admin].[schema-ledger]</c>; a failed statement is a problem, never a drop.
/// </summary>
public static class ModelSchemaApplier
{
    /// <summary>The admin module's own models, read from the shipped files before anything else (the bootstrap, design §3.4c, <see cref="AdminModule"/>); a test may replace it.</summary>
    public static Func<IServiceProvider, IReadOnlyList<PublishedDefinition>> Bootstrap { get; set; } = _ => AdminModule.ShippedModels();

    /// <summary>Every module with models.</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default) => (await RunCoreAsync(services, null, [], "system", null, false, ct)).Problems;

    /// <summary>One module: its schema (created even when it has no model yet, as on publishing the module) and its models.</summary>
    public static async Task<IReadOnlyList<string>> ApplyModuleAsync(IServiceProvider services, string module, string actor, CancellationToken ct = default)
    {
        if (!Slug.IsValid(module)) return [];
        return (await RunCoreAsync(services, [module], [], actor, null, false, ct)).Problems;
    }

    /// <summary>
    /// SCRUM-1257: the modules a change set touches, after its versions are published (inside its transaction): their schemas, tables, columns and indexes, every change written to the ledger with
    /// the change set. The caller fails the whole set when <see cref="SchemaRun.Failed"/>.
    /// </summary>
    public static Task<SchemaRun> ApplyModulesAsync(IServiceProvider services, IReadOnlyCollection<string> modules, string actor, int? changeSet, CancellationToken ct = default)
        => RunCoreAsync(services, modules.Where(Slug.IsValid).Distinct(StringComparer.Ordinal).ToList(), [], actor, changeSet, false, ct);

    /// <summary>
    /// SCRUM-1257 (design §3.4a, Check): the plan only, nothing is run and nothing is written: the SQL the publish of <paramref name="drafts"/> would run for <paramref name="modules"/>. A draft model
    /// stands in for the published model of the same key; a module or model that does not exist yet is planned from nothing.
    /// </summary>
    public static Task<SchemaRun> PlanAsync(IServiceProvider services, IReadOnlyCollection<string> modules, IReadOnlyList<PublishedDefinition> drafts, CancellationToken ct = default)
        => RunCoreAsync(services, modules.Where(Slug.IsValid).Distinct(StringComparer.Ordinal).ToList(), drafts, "system", null, true, ct);

    private static async Task<SchemaRun> RunCoreAsync(IServiceProvider services, IReadOnlyCollection<string>? onlyModules, IReadOnlyList<PublishedDefinition> drafts, string actor, int? changeSet,
        bool dryRun, CancellationToken ct)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("ModelSchemaApplier");
        var problems = new List<string>();
        var planned = new List<SchemaChange>();
        var done = new List<SchemaResult>();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) { log?.LogInformation("Models: skipped, the database is not SQL Server."); return new SchemaRun(planned, done, problems); }
        if (onlyModules is { Count: 0 }) return new SchemaRun(planned, done, problems);

        // the bootstrap first: the admin module's own models from the shipped files win over a stored copy of the same key, so the ledger exists before anything else is written;
        // SCRUM-1257: a draft model (the plan of a change set) stands in for the published model of its key
        var bootstrap = Bootstrap(services);
        var draftModels = drafts.Where(d => d.Kind == SlugKinds.Model && bootstrap.All(b => b.Key != d.Key)).ToList();
        var stored = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct);
        var models = bootstrap.Concat(draftModels).Concat(stored.Where(s => bootstrap.All(b => b.Key != s.Key) && draftModels.All(d => d.Key != s.Key)))
            .Select(ModelTable.From).OfType<ModelTable>()
            .Where(m => onlyModules is null || onlyModules.Contains(m.Module))
            .GroupBy(m => m.Module, StringComparer.Ordinal)
            .OrderBy(g => g.Key == Slug.AdminModule ? 0 : 1).ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var modules = models.Select(g => g.Key).ToList();
        if (onlyModules is not null) modules.AddRange(onlyModules.Where(m => !modules.Contains(m)).OrderBy(m => m, StringComparer.Ordinal));
        var ledger = new List<SchemaResult>();
        int applied = 0;
        bool? canCreateSchema = null;   // SCRUM-1256: asked once, only when a schema is missing
        foreach (var module in modules)
        {
            var schema = new SchemaChange("create-schema", module, null, ModelSql.Name(module), ModelSql.EnsureSchema(module));
            var exists = Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT CASE WHEN SCHEMA_ID(@p0) IS NULL THEN 0 ELSE 1 END;", [module], ct), CultureInfo.InvariantCulture) == 1;
            if (!exists)
            {
                canCreateSchema ??= await CanCreateSchemaAsync(db, ct);
                if (canCreateSchema == false)
                {
                    problems.Add($"create-schema {ModelSql.Name(module)}: {ModelSql.NoSchemaRight}");
                    continue;
                }
                planned.Add(schema);
                if (!dryRun && !await RunAsync(db, schema, 0, ledger, problems, ct)) continue;
                if (!dryRun) applied++;
            }
            foreach (var read in models.FirstOrDefault(g => g.Key == module) ?? Enumerable.Empty<ModelTable>())
            {
                if (read.Adopted && read.Fields.Count == 0) continue;   // SCRUM-1302 (A7): no table of its own; SCRUM-1418: and no column of its own in the old one
                var model = read;
                ExistingTable? existing;
                try
                {
                    model = await PlacedAsync(services, db, read, ct);
                    if (model.Adopted && model.Store is null && services.GetService<EntityCatalog>() is not null)
                    {
                        problems.Add($"model {model.Module}.{model.Slug}: its table or an old column it names is not found, so its new fields have no column." + $" | مدل {model.Module}.{model.Slug}: جدول یا ستون پیشینی که نام می‌برد پیدا نشد، پس فیلدهای تازه‌اش ستونی ندارند.");
                        continue;
                    }
                    existing = exists || model.Adopted ? await ReadAsync(db, model, ct) : null;
                }
                catch (DbException ex) { problems.Add($"model {model.Module}.{model.Slug}: {ex.Message}"); continue; }
                // SCRUM-1270: a converted model takes over its record table once, with every row, instead of a new empty table: at start, after a migrator package and when a change set publishes
                // the model (the release step); a plan (dry run) lists the move and leaves the columns the model adds for after it. Recovery: the move runs as one transaction (all or nothing);
                // a move that stopped halfway before that (the table transferred but not renamed, an empty model table made over it, a column not renamed, a choice not filled) is finished
                if (model.Legacy is { } legacy)
                {
                    var where = $"model {model.Module}.{model.Slug}";
                    LegacySource? source;
                    try { source = await LegacySourceAsync(db, model, legacy, existing is not null, ct); }
                    catch (DbException ex) { problems.Add($"{where}: {ex.Message}"); continue; }
                    if (source is { Blocked: true }) { problems.Add($"{where}: both its table and the record table of {legacy.RecordType} have rows; the record table is not moved over it, merge them by hand."); source = null; }
                    if (source is not null)
                    {
                        var move = ModelSchemaPlanner.Move(model, source.Columns, source.Transferred, replaceEmpty: existing is not null);
                        planned.AddRange(move);
                        if (dryRun) { planned.AddRange(ModelSchemaPlanner.FillChoices(model)); continue; }
                        var (ok, count) = await RunAllAsync(db, move, model.Version, ledger, problems, ct);
                        applied += count;
                        if (!ok) { problems.Add($"{where}: the table of {legacy.RecordType} was not moved (the move was rolled back as a whole); the model's table waits, the move runs again at the next start."); continue; }
                        try { existing = await ReadAsync(db, model, ct); }
                        catch (DbException ex) { problems.Add($"{where}: {ex.Message}"); continue; }
                        if (existing is null) { problems.Add($"{where}: the moved table of {legacy.RecordType} is not found; the model's table waits."); continue; }
                    }
                    if (existing is not null && ModelSchemaPlanner.Resume(model, existing) is { Count: > 0 } resume)
                    {
                        planned.AddRange(resume);
                        if (!dryRun)
                        {
                            var (ok, count) = await RunAllAsync(db, resume, model.Version, ledger, problems, ct);
                            applied += count;
                            // the slugs are not added empty next to the columns that hold their data
                            if (!ok) { problems.Add($"{where}: the columns of the moved table were not renamed; the columns the model adds wait for the next start."); continue; }
                            try { existing = await ReadAsync(db, model, ct); }
                            catch (DbException ex) { problems.Add($"{where}: {ex.Message}"); continue; }
                        }
                    }
                }
                var (changes, refused) = ModelSchemaPlanner.Plan(model, existing);
                problems.AddRange(refused);
                // SCRUM-1418: without the right to alter the old table a new field waits and the model works on without it; a type change is refused with its publish
                if (model.Adopted && changes.Count > 0 && !await MayAlterAsync(db, model.Table, ct))
                {
                    if (changes.All(c => c.Change == "add-column" && c.Refusal is null)) { problems.Add($"model {model.Module}.{model.Slug}: {ModelSql.NoAlterRight(model.Table)}"); continue; }
                    changes = [changes[0] with { Refusal = ModelSql.NoAlterRight(model.Table) }];
                }
                planned.AddRange(changes);
                if (!dryRun && changes.Any(c => c.Change == "rename-column" || c.Change == "fill-column" || c.Change == "add-default" || c.Refusal is not null))   // SCRUM-1418: a type change is done whole or not at all
                    applied += (await RunAllAsync(db, changes, model.Version, ledger, problems, ct)).Applied;
                else if (!dryRun)
                    foreach (var change in changes)
                        if (await RunAsync(db, change, model.Version, ledger, problems, ct)) applied++;
                        else if (change.Change == "create-table") break;
                // SCRUM-1270 (recovery): a choice fill runs while a row waits for it, not only right after the move, so a fill that failed is done at the next start
                if (existing is not null)
                    foreach (var choice in ModelSchemaPlanner.Fills(model, existing))
                    {
                        var fill = ModelSchemaPlanner.FillChoice(model, choice);
                        bool pending;
                        try { pending = await ChoicePendingAsync(db, model, choice, existing, ct); }
                        catch (DbException ex) { problems.Add($"{fill.Change} {fill.Target}: {ex.Message}"); continue; }
                        if (!pending) continue;
                        planned.Add(fill);
                        if (!dryRun && await RunAsync(db, fill, model.Version, ledger, problems, ct)) applied++;
                    }
                // SCRUM-1270: a value a customer added to the value list is kept in the rows (the engine keeps a choice a row holds); it is reported until it is one of the field's choices
                if (existing is not null && !dryRun)
                    foreach (var choice in ModelSchemaPlanner.Fills(model, existing))
                    {
                        List<string> held;
                        try { held = (await RecordDb.RowsAsync(db, ModelSchemaPlanner.HeldChoices(model, choice), [], ["value"], ct)).Select(r => Convert.ToString(r["value"], CultureInfo.InvariantCulture) ?? "").ToList(); }
                        catch (DbException) { continue; }   // the choice column is not there yet: the next start tells
                        var choices = model.Fields.First(f => f.Slug == choice.Field).Choices;
                        if (held.Where(v => v.Length > 0 && !choices.Contains(v, StringComparer.Ordinal)).ToList() is { Count: > 0 } extra)
                            problems.Add($"model {model.Module}.{model.Slug}: the field '{choice.Field}' holds values that are not among its choices: {string.Join(", ", extra)} (rows of the value list {choice.RecordType}, whose titles stay in {RecordSql.Quoted(choice.RecordType)}). The rows keep them; add them as choices of the model in the model designer.");
                    }
            }
            done.AddRange(ledger);
            if (!dryRun) await WriteLedgerAsync(db, ledger, actor, changeSet, problems, ct);   // per module: the admin module's ledger table exists after its own first pass
        }
        if (applied > 0) log?.LogInformation("Models: {Modules} modules, {Changes} schema changes applied.", modules.Count, applied);
        if (!dryRun) foreach (var p in problems) log?.LogError("Model schema problem: {Problem}", p);
        return new SchemaRun(planned, done, problems);
    }

    /// <summary>SCRUM-1256: whether the login of the application may create a schema in this database (HAS_PERMS_BY_NAME; db_owner, or CREATE SCHEMA granted). An unknown answer counts as yes, so the statement itself reports its error.</summary>
    private static async Task<bool> CanCreateSchemaAsync(PEMSDbContext db, CancellationToken ct)
    {
        try { return Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT ISNULL(HAS_PERMS_BY_NAME(NULL, N'DATABASE', N'CREATE SCHEMA'), 1);", [], ct), CultureInfo.InvariantCulture) == 1; }
        catch (DbException) { return true; }
    }

    /// <summary>SCRUM-1418: whether the login may alter the table; an unknown answer counts as yes, as <see cref="CanCreateSchemaAsync"/>.</summary>
    internal static async Task<bool> MayAlterAsync(PEMSDbContext db, string table, CancellationToken ct)
    {
        try { return Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT ISNULL(HAS_PERMS_BY_NAME(@p0, N'OBJECT', N'ALTER'), 1);", [table], ct), CultureInfo.InvariantCulture) == 1; }
        catch (DbException) { return true; }
    }

    /// <summary>
    /// SCRUM-1418: the model with what only the database context knows: the adopted table its own columns stand in (with the old columns of the changed fields as they were read), and the tables the
    /// changed lookups point to. An adoption that is refused has no <see cref="ModelTable.Store"/>, so nothing is planned (its registration says why).
    /// </summary>
    internal static async Task<ModelTable> PlacedAsync(IServiceProvider services, PEMSDbContext db, ModelTable model, CancellationToken ct)
    {
        if (model.Adopted && services.GetService<EntityCatalog>() is { } catalog && model.Payload is { } payload)
        {
            var type = ModelRecords.Parse(model.Module, model.Slug, payload);
            model = model with { Store = ModelAdoptions.Resolve(type with { Adopt = type.Adopt?.Earlier ?? type.Adopt }, catalog, db.Model, new HashSet<string>()).Table };
        }
        var targets = new Dictionary<string, (string Table, string Key)>(StringComparer.Ordinal);
        foreach (var field in model.Fields.Where(f => f.Type == "lookup" && f.Target is not null && model.Changed.GetValueOrDefault(f.Slug) is { Convert: true }))
        {
            var adopted = ModelAdoptions.TableOf(field.Target);
            (string Table, string Key)? target = RecordEntityLookups.EntityName(field.Target) is { } entity ? RecordWhere.EntityKeyTable(entity) is { } e ? (e.Table, e.Key) : null
                : RecordSql.IsModelKey(field.Target, out _, out _) ? (RecordSql.Quoted(field.Target!), adopted?.Columns["id"] ?? "[id]") : null;
            if (target is { } to && await ExistsAsync(db, to.Table, ct)) targets[field.Slug] = to;
        }
        return targets.Count == 0 ? model : model with { Targets = targets };
    }

    /// <summary>Whether the table, or the view of a table-per-type model, is in the database.</summary>
    private static async Task<bool> ExistsAsync(PEMSDbContext db, string table, CancellationToken ct)
        => await RecordDb.ScalarAsync(db, "SELECT OBJECT_ID(@p0);", [table], ct) is not null;

    private static async Task<bool> RunAsync(PEMSDbContext db, SchemaChange change, int version, List<SchemaResult> ledger, List<string> problems, CancellationToken ct)
    {
        if (change.Refusal is { } refusal)
        {
            ledger.Add(new SchemaResult(change, version, "failed", refusal));
            problems.Add($"{change.Change} {change.Target}: {refusal}");
            return false;
        }
        try
        {
            // SCRUM-1418: the values of a large table take longer than a page may
            await RecordDb.RunAsync(db, change.Sql, [], c => { c.CommandTimeout = Math.Max(c.CommandTimeout, 600); return c.ExecuteNonQueryAsync(ct); }, ct);
            if (change.Count is { } count && (await RecordDb.RowsAsync(db, count, [], ["rows", "converted", "left"], ct)) is [var row])
                change = change with { Sql = $"{change.Sql} -- rows: {row["rows"]}, converted: {row["converted"]}, not converted: {row["left"]}" };
            ledger.Add(new SchemaResult(change, version, "applied", null));
            return true;
        }
        catch (DbException ex)
        {
            ledger.Add(new SchemaResult(change, version, "failed", ex.Message));
            problems.Add($"{change.Change} {change.Target}: {ex.Message}");
            return false;
        }
    }

    /// <summary>SCRUM-1257: writes the ledger rows of changes that were rolled back with their change set (the transaction took the ledger rows with it), so a failed publish stays on record.</summary>
    public static async Task WriteFailedAsync(IServiceProvider services, IReadOnlyList<SchemaResult> results, string actor, int? changeSet, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (results.Count == 0 || !db.Database.IsSqlServer()) return;
        var ledger = results.Select(r => r with { Result = "failed", Error = r.Error ?? "rolled back with its change set" }).ToList();
        await WriteLedgerAsync(db, ledger, actor, changeSet, [], ct);
    }

    /// <summary>
    /// SCRUM-1270: the record table a model takes over: its columns and whether it is already in the module's schema under its old name (a half move); null when there is none to take (never
    /// there, already moved, or, when the model's table exists, empty). <see cref="LegacySource.Blocked"/>: the model's table exists and both have rows, so nothing is moved.
    /// </summary>
    private sealed record LegacySource(IReadOnlyCollection<string> Columns, bool Transferred, bool Blocked = false);

    private static async Task<LegacySource?> LegacySourceAsync(PEMSDbContext db, ModelTable model, ModelLegacy legacy, bool targetExists, CancellationToken ct)
    {
        var transferred = ModelSchemaPlanner.TransferredName(model.Module, legacy);
        var columns = await ColumnsOfAsync(db, transferred, ct);
        var table = transferred;
        if (columns.Count == 0) { table = RecordSql.Quoted(legacy.RecordType); columns = await ColumnsOfAsync(db, table, ct); }
        if (columns.Count == 0) return null;
        var source = new LegacySource(columns, table == transferred);
        if (!targetExists) return source;
        // the model's table exists too: an empty one made over a half move gives way to the old rows; an empty old table (made again by the record schema) is left alone
        if (!await HasRowsAsync(db, table, ct)) return null;
        return await HasRowsAsync(db, ModelSql.Table(model.Module, model.Slug), ct) ? source with { Blocked = true } : source;
    }

    /// <summary>The columns of a table (a bracketed two-part name built from checked keys); empty when the table does not exist.</summary>
    private static async Task<List<string>> ColumnsOfAsync(PEMSDbContext db, string table, CancellationToken ct)
    {
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [table], ct), CultureInfo.InvariantCulture) == 0) return [];
        return (await RecordDb.RowsAsync(db, ModelSql.Columns.Replace("@table", "@p0"), [table], ["name", "type", "max", "precision", "scale"], ct)).Select(r => (string)r["name"]!).ToList();
    }

    private static async Task<bool> HasRowsAsync(PEMSDbContext db, string table, CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {table}) THEN 1 ELSE 0 END;", [], ct), CultureInfo.InvariantCulture) == 1;

    /// <summary>SCRUM-1270 (recovery): whether a row still waits for a choice fill; never when the value list's table is gone; always when the choice column is not there yet (a plan, or just added).</summary>
    private static async Task<bool> ChoicePendingAsync(PEMSDbContext db, ModelTable model, ModelLegacyChoice choice, ExistingTable existing, CancellationToken ct)
    {
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [RecordSql.Quoted(choice.RecordType)], ct), CultureInfo.InvariantCulture) == 0) return false;
        if (!existing.Columns.ContainsKey(choice.Field)) return true;
        return Convert.ToInt32(await RecordDb.ScalarAsync(db, ModelSchemaPlanner.ChoicePending(model, choice), [], ct), CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>
    /// SCRUM-1270 (recovery): runs <paramref name="changes"/> as one: in a transaction of its own, or in the running one (a change set's, which fails as a whole). On a failure nothing of them stays:
    /// the ones that ran are rolled back and written to the ledger as failed. Returns whether all ran and how many were applied.
    /// </summary>
    private static async Task<(bool Ok, int Applied)> RunAllAsync(PEMSDbContext db, IReadOnlyList<SchemaChange> changes, int version, List<SchemaResult> ledger, List<string> problems, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            return await RunAllBodyAsync(db, changes, version, ledger, problems, ownsTransaction: false, ct);

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(
            () => RunAllBodyAsync(db, changes, version, ledger, problems, ownsTransaction: true, ct));
    }

    private static async Task<(bool Ok, int Applied)> RunAllBodyAsync(PEMSDbContext db, IReadOnlyList<SchemaChange> changes, int version, List<SchemaResult> ledger, List<string> problems, bool ownsTransaction, CancellationToken ct)
    {
        var results = new List<SchemaResult>();
        var ok = true;
        await using (var own = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null)
        {
            foreach (var change in changes)
                if (!await RunAsync(db, change, version, results, problems, ct)) { ok = false; break; }
            if (own is not null)
            {
                try
                {
                    if (ok) await own.CommitAsync(ct);
                    else await own.RollbackAsync(ct);
                }
                catch (Exception ex) when (ex is DbException or InvalidOperationException)
                {
                    if (ok) problems.Add($"model schema: the move could not be committed: {ex.Message}");
                    ok = false;   // a failed rollback: the server has already rolled the transaction back
                }
            }
        }
        if (!ok) results = results.Select(r => r.Result == "applied" ? r with { Result = "failed", Error = "rolled back: another step of the same move failed" } : r).ToList();
        ledger.AddRange(results);
        return (ok, ok ? results.Count : 0);
    }

    internal static async Task<ExistingTable?> ReadAsync(PEMSDbContext db, ModelTable model, CancellationToken ct)
    {
        var name = model.Table;
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [name], ct), CultureInfo.InvariantCulture) == 0) return null;
        var columns = await RecordDb.RowsAsync(db, ModelSql.Columns.Replace("@table", "@p0"), [name], ["name", "type", "max", "precision", "scale"], ct);
        var declared = columns.ToDictionary(c => (string)c["name"]!, c => RecordSql.Declared((string)c["type"]!, Convert.ToInt32(c["max"], CultureInfo.InvariantCulture), Convert.ToInt32(c["precision"], CultureInfo.InvariantCulture), Convert.ToInt32(c["scale"], CultureInfo.InvariantCulture)), StringComparer.OrdinalIgnoreCase);
        var indexes = (await RecordDb.RowsAsync(db, ModelSql.IndexNames, [name], ["name"], ct)).Select(r => (string)r["name"]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existing = new ExistingTable(declared, indexes);
        if (model.Changed.Count == 0) return existing;
        // SCRUM-1418: what a type change asks besides; no model without one pays for it
        async Task<List<Dictionary<string, object?>>> Rows(string sql, IReadOnlyList<object?> of, params string[] names) => await RecordDb.RowsAsync(db, sql, of, names, ct);
        var oldTypes = new Dictionary<string, string>(StringComparer.Ordinal);
        var required = new List<RequiredColumn>();
        foreach (var field in model.Fields.Where(f => model.Store is not null && model.Changed.GetValueOrDefault(f.Slug)?.Column is not null))
        {
            if ((await RecordDb.ScalarAsync(db, ModelSql.ReadType, [$"SELECT o.[value] FROM ({FieldRetype.OldValues(model.Store!, field.Slug)}) o"], ct)) is string read) oldTypes[field.Slug] = read;
            var payload = model.Payload!["adopt"] as JsonObject;
            if (payload?["write"] is not JsonValue w || !w.TryGetValue<bool>(out var write) || !write) continue;   // the engine adds no rows there
            foreach (var (table, column) in OldColumns(model.Store!, field.Slug))
                foreach (var row in await Rows(ModelSql.RequiredColumn, [table, column[1..^1].Replace("]]", "]", StringComparison.Ordinal)], "type", "keyed"))
                    required.Add(new(field.Slug, table, column, (string)row["type"]!, Convert.ToInt32(row["keyed"], CultureInfo.InvariantCulture) == 1));
        }
        return existing with
        {
            Types = (await Rows(ModelSql.TypeMarks, [name], "name", "type")).ToDictionary(r => (string)r["name"]!, r => (string)r["type"]!, StringComparer.OrdinalIgnoreCase),
            IndexColumns = (await Rows(ModelSql.IndexColumns, [name], "index", "column")).Select(r => ((string)r["index"]!, (string)r["column"]!)).ToList(),
            OldTypes = oldTypes, Required = required,
        };
    }

    /// <summary>SCRUM-1418: the plain columns of the record's own row (its table with it) an old mapping writes; none for a side row or a link list.</summary>
    private static IEnumerable<(string Table, string Column)> OldColumns(AdoptedTable store, string field)
    {
        if (store.Children.ContainsKey(field) || store.Links.ContainsKey(field)) return [];
        string?[] columns = store.References.TryGetValue(field, out var reference) ? [reference.Id, reference.Type]
            : [store.Values.TryGetValue(field, out var stored) ? stored.Column : store.Columns[field]];
        return columns.OfType<string>().Select(c => (store.Parts is not { } parts ? store.Table : store.BaseColumns.Contains(c) ? parts.Base : parts.Child, c));
    }

    private static async Task WriteLedgerAsync(PEMSDbContext db, List<SchemaResult> ledger, string actor, int? changeSet, List<string> problems, CancellationToken ct)
    {
        foreach (var (change, version, result, error) in ledger)
        {
            try { await RecordDb.ExecuteAsync(db, ModelSql.Ledger, [change.Module, change.Model, version == 0 ? null : version, change.Change, change.Target, change.Sql, result, error, actor, changeSet], ct); }
            catch (DbException ex) { problems.Add($"schema ledger: {ex.Message}"); break; }
        }
        ledger.Clear();
    }
}

/// <summary>When a module or a model is published, its module's schema and tables are applied at once (additive only; problems are logged, kept in the ledger and returned).</summary>
public sealed class ModelSchemaOnPublish(IServiceProvider services) : IDefinitionPublished
{
    public async Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (appKey != "core") return [];
        if (DefinitionPublishScope.Current is not null) return [];   // SCRUM-1257: a change set applies the schema of every module it touches once, after all its versions, and fails as a whole
        string module;
        if (kind == SlugKinds.Module && Slug.TryParseKey(kind, key, out var m, out _, out _)) module = m;
        else if (kind == SlugKinds.Model && Slug.TryParseKey(kind, key, out var mm, out _, out _)) module = mm;
        else return [];
        return await ModelSchemaApplier.ApplyModuleAsync(services, module, actor, ct);
    }
}
