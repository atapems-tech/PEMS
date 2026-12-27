using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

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
public static partial class ModelSchemaApplier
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
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) { log?.LogInformation("Models: skipped, the database is not SQL Server."); return new SchemaRun([], [], []); }
        if (onlyModules is { Count: 0 }) return new SchemaRun([], [], []);

        // the admin module first, so the ledger exists before anything else is written; a model of it the store does not hold yet is read from the shipped files (the bootstrap)
        // SCRUM-1257: a draft model (the plan of a change set) stands in for the published model of its key; SCRUM-1455: each with the read-only parts of the package, so a table of the platform keeps its columns
        var draftModels = drafts.Where(d => d.Kind == SlugKinds.Model).Select(FixedModels.Shipped.Over);
        var stored = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct);
        var models = draftModels.Concat(stored.Select(FixedModels.Shipped.Over)).Concat(Bootstrap(services)).DistinctBy(m => m.Key)
            .Select(ModelTable.From).OfType<ModelTable>()
            .Where(m => onlyModules is null || onlyModules.Contains(m.Module))
            .GroupBy(m => m.Module, StringComparer.Ordinal)
            .OrderBy(g => g.Key == Slug.AdminModule ? 0 : 1).ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var modules = models.Select(g => g.Key).ToList();
        if (onlyModules is not null) modules.AddRange(onlyModules.Where(m => !modules.Contains(m)).OrderBy(m => m, StringComparer.Ordinal));
        return await new Work(services, db, dryRun, ct).RunAsync(modules, models, actor, changeSet, log);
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
