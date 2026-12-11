using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1252 (W1-A of SCRUM-1250, design §3.4 schema rule, §3.4c, §3.4d): the general schema applier. Every module has its own SQL schema named by its slug, every model its table
// [module-slug].[model-slug], every field its column [field-slug]; the system columns are slugs too. Every identifier comes from a valid slug and is bracketed. Additive only: a schema, a table,
// a nullable column, an index, a wider column. Narrowing, a type change, a rename or a drop is never done live: it is reported and waits for a release. Every change is written to
// [admin].[schema-ledger]. The record types of schema mod (RecordSchemaApplier) are not touched: this applier serves the models only.

/// <summary>One field of a model: a nullable column named by its slug.</summary>
public sealed record ModelField(string Slug, string Type, int? MaxLength, bool Multiline, int Precision, int Scale)
{
    public string SqlType => RecordSql.SqlTypeOf(Type, MaxLength, Multiline, Precision, Scale);
}

/// <summary>An index of a model on field slugs (system columns included).</summary>
public sealed record ModelIndex(IReadOnlyList<string> Fields, bool Unique);

/// <summary>A model as the schema sees it: its module, its slug, its fields and indexes, and the published version (for the ledger).</summary>
public sealed record ModelTable(string Module, string Slug, IReadOnlyList<ModelField> Fields, IReadOnlyList<ModelIndex> Indexes, int Version = 0)
{
    /// <summary>The model of a published <c>model</c> definition (key <c>m.x</c>); null for a key that is not a slug address or a payload that is not an object.</summary>
    public static ModelTable? From(PublishedDefinition definition)
    {
        if (!Slug.TryParseKey(SlugKinds.Model, definition.Key, out var module, out _, out var slug)) return null;
        JsonObject? root;
        try { root = JsonNode.Parse(definition.PayloadJson) as JsonObject; }
        catch (JsonException) { return null; }
        return root is null ? null : Parse(module, slug, root, definition.VersionNumber);
    }

    public static ModelTable Parse(string module, string slug, JsonObject payload, int version = 0)
    {
        static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        var fields = (payload["fields"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(f => new ModelField(KindChecks.Str(f["slug"]) ?? "", KindChecks.Str(f["type"]) ?? "text", Int(f["maxLength"]), f["multiline"] is JsonValue m && m.TryGetValue<bool>(out var ml) && ml,
                Int(f["precision"]) ?? 18, Int(f["scale"]) ?? 2))
            .Where(f => Slug.IsValid(f.Slug)).ToList();
        var indexes = (payload["indexes"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(i => new ModelIndex((i["fields"] as JsonArray ?? []).Select(KindChecks.Str).OfType<string>().ToList(), i["unique"] is JsonValue u && u.TryGetValue<bool>(out var uq) && uq))
            .Where(i => i.Fields.Count > 0).ToList();
        return new ModelTable(module, slug, fields, indexes, version);
    }
}

/// <summary>The SQL of the model tables (SQL Server). Every name is a valid slug in brackets; anything else is refused.</summary>
public static class ModelSql
{
    /// <summary>The system columns of every model table, by slug, with their declaration (the names a model may not use for a field, <see cref="Slug.SystemColumns"/>).</summary>
    public static IReadOnlyList<(string Slug, string Type)> SystemColumns { get; } =
    [
        ("id", "int"), ("is-active", "bit"), ("created-at", "datetime2"), ("created-by", "nvarchar(256)"), ("updated-at", "datetime2"), ("updated-by", "nvarchar(256)"), ("row-version", "timestamp"),
    ];

    /// <summary>A slug as a bracketed SQL name.</summary>
    public static string Name(string slug) => Slug.IsValid(slug) ? "[" + slug + "]" : throw new ArgumentException($"'{slug}' is not a slug.", nameof(slug));

    /// <summary>The table of a model: <c>[module].[model]</c>.</summary>
    public static string Table(string module, string model) => Name(module) + "." + Name(model);

    /// <summary>SCRUM-1256: what an administrator does when the login of the application may not create schemas (docs/deployment/CODE_FIRST_DATABASE.md, "Rights of the database login").</summary>
    public const string NoSchemaRight = "the database login may not create schemas; make it db_owner of this database (ALTER ROLE db_owner ADD MEMBER [login-user]) or GRANT CREATE SCHEMA TO [login-user]. The module's tables wait until then; nothing else is affected.";

    public static string EnsureSchema(string module) => $"IF SCHEMA_ID(N'{Slugged(module)}') IS NULL EXEC(N'CREATE SCHEMA {Name(module)}');";

    private static string Slugged(string slug) => Slug.IsValid(slug) ? slug : throw new ArgumentException($"'{slug}' is not a slug.", nameof(slug));

    public static string CreateTable(ModelTable t)
    {
        var x = Slugged(t.Slug);
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE ").Append(Table(t.Module, t.Slug)).Append(" (")
          .Append("[id] int IDENTITY(1,1) NOT NULL CONSTRAINT [pk-").Append(x).Append("] PRIMARY KEY, ")
          .Append("[is-active] bit NOT NULL CONSTRAINT [df-").Append(x).Append("-is-active] DEFAULT (1), ")
          .Append("[created-at] datetime2 NOT NULL CONSTRAINT [df-").Append(x).Append("-created-at] DEFAULT (SYSUTCDATETIME()), [created-by] nvarchar(256) NULL, ")
          .Append("[updated-at] datetime2 NULL, [updated-by] nvarchar(256) NULL, [row-version] rowversion NOT NULL");
        foreach (var f in t.Fields) sb.Append(", ").Append(Name(f.Slug)).Append(' ').Append(f.SqlType).Append(" NULL");
        sb.Append(");");
        return sb.ToString();
    }

    public static string AddColumn(ModelTable t, ModelField f) => $"ALTER TABLE {Table(t.Module, t.Slug)} ADD {Name(f.Slug)} {f.SqlType} NULL;";

    public static string WidenColumn(ModelTable t, ModelField f) => $"ALTER TABLE {Table(t.Module, t.Slug)} ALTER COLUMN {Name(f.Slug)} {f.SqlType} NULL;";

    /// <summary>The name of an index: <c>ux-</c> (unique) or <c>ix-</c> and its field slugs; a name longer than 128 is cut and ends in a short hash of the whole.</summary>
    public static string IndexName(ModelIndex index)
    {
        var name = (index.Unique ? "ux-" : "ix-") + string.Join("-", index.Fields.Select(Slugged));
        if (name.Length <= 128) return name;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8].ToLowerInvariant();
        return name[..119].TrimEnd('-') + "-" + hash;
    }

    public static string CreateIndex(ModelTable t, ModelIndex index)
        => $"CREATE {(index.Unique ? "UNIQUE " : "")}INDEX [{IndexName(index)}] ON {Table(t.Module, t.Slug)} ({string.Join(", ", index.Fields.Select(Name))});";

    /// <summary>The bracketed two-part name for OBJECT_ID (a parameter, never inlined).</summary>
    public static string ObjectName(string module, string model) => Table(module, model);

    public const string Columns = RecordSql.Columns;

    public const string IndexNames = "SELECT i.name FROM sys.indexes i WHERE i.object_id = OBJECT_ID(@p0, N'U') AND i.name IS NOT NULL;";

    /// <summary>One row of <c>[admin].[schema-ledger]</c>, written only when the ledger table exists (it is itself made by this applier from the admin module); @p9 is the change set (SCRUM-1257) or null.</summary>
    public const string Ledger = """
        IF OBJECT_ID(N'[admin].[schema-ledger]', N'U') IS NOT NULL
        INSERT INTO [admin].[schema-ledger] ([module], [model], [version], [change], [target], [sql], [result], [error], [created-by], [change-set]) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9);
        """;
}

/// <summary>One planned schema change: create-schema, create-table, add-column, add-index or widen-column, with its SQL.</summary>
public sealed record SchemaChange(string Change, string Module, string? Model, string Target, string Sql);

/// <summary>SCRUM-1257: one schema change that was run: <c>applied</c> or <c>failed</c> (with the error).</summary>
public sealed record SchemaResult(SchemaChange Change, int Version, string Result, string? Error);

/// <summary>
/// SCRUM-1257: what a run of the applier planned (<see cref="Planned"/>, every change in order, also in a dry run) and did (<see cref="Done"/>, empty in a dry run); <see cref="Problems"/> are what may not
/// be done live (narrowing, a type change, a system column) and the failures.
/// </summary>
public sealed record SchemaRun(IReadOnlyList<SchemaChange> Planned, IReadOnlyList<SchemaResult> Done, IReadOnlyList<string> Problems)
{
    public bool Failed => Done.Any(d => d.Result == "failed");
}

/// <summary>What the database has of a model table: its columns (slug to declared type, in the words of <see cref="RecordSql.Declared"/>) and its index names.</summary>
public sealed record ExistingTable(IReadOnlyDictionary<string, string> Columns, IReadOnlySet<string> Indexes);

/// <summary>The planner: the additive changes from what the table has to what the model says, and what may not be done live. Pure.</summary>
public static class ModelSchemaPlanner
{
    public static (IReadOnlyList<SchemaChange> Changes, IReadOnlyList<string> Problems) Plan(ModelTable model, ExistingTable? existing)
    {
        var changes = new List<SchemaChange>();
        var problems = new List<string>();
        var where = $"model {model.Module}.{model.Slug}";
        var known = model.Fields.Select(f => f.Slug).Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        if (model.Fields.FirstOrDefault(f => Slug.SystemColumns.Contains(f.Slug, StringComparer.Ordinal)) is { } clash)
        {
            problems.Add($"{where}: the field '{clash.Slug}' has the slug of a system column; the table is not touched.");
            return (changes, problems);
        }
        if (existing is null)
            changes.Add(new SchemaChange("create-table", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug), ModelSql.CreateTable(model)));
        else
            foreach (var field in model.Fields)
            {
                if (!existing.Columns.TryGetValue(field.Slug, out var declared))
                    changes.Add(new SchemaChange("add-column", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug) + "." + ModelSql.Name(field.Slug), ModelSql.AddColumn(model, field)));
                else if (!string.Equals(declared, field.SqlType, StringComparison.OrdinalIgnoreCase))
                {
                    if (Widens(declared, field.SqlType))
                        changes.Add(new SchemaChange("widen-column", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug) + "." + ModelSql.Name(field.Slug), ModelSql.WidenColumn(model, field)));
                    else
                        problems.Add($"{where}: the column '{field.Slug}' is {declared}, the model says {field.SqlType}; narrowing or changing a type waits for a release, the column is kept.");
                }
            }
        foreach (var index in model.Indexes)
        {
            if (index.Fields.FirstOrDefault(f => !known.Contains(f)) is { } unknown) { problems.Add($"{where}: the index names '{unknown}', which is not a field."); continue; }
            if (existing is not null && existing.Indexes.Contains(ModelSql.IndexName(index))) continue;
            changes.Add(new SchemaChange("add-index", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug) + " " + ModelSql.IndexName(index), ModelSql.CreateIndex(model, index)));
        }
        return (changes, problems);
    }

    /// <summary>True when <paramref name="wanted"/> holds every value of <paramref name="declared"/>: a longer text, or a decimal with as many integer digits and as many decimals or more.</summary>
    public static bool Widens(string declared, string wanted)
    {
        if (TryText(declared, out var a) && TryText(wanted, out var b)) return b > a;
        if (TryDecimal(declared, out var p1, out var s1) && TryDecimal(wanted, out var p2, out var s2)) return (p2, s2) != (p1, s1) && s2 >= s1 && p2 - s2 >= p1 - s1;
        return false;
    }

    /// <summary>nvarchar(n) as n, nvarchar(max) as int.MaxValue.</summary>
    private static bool TryText(string type, out int length)
    {
        length = 0;
        if (!type.StartsWith("nvarchar(", StringComparison.OrdinalIgnoreCase) || !type.EndsWith(')')) return false;
        var inner = type[9..^1];
        if (inner.Equals("max", StringComparison.OrdinalIgnoreCase)) { length = int.MaxValue; return true; }
        return int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out length);
    }

    private static bool TryDecimal(string type, out int precision, out int scale)
    {
        precision = scale = 0;
        if (!type.StartsWith("decimal(", StringComparison.OrdinalIgnoreCase) || !type.EndsWith(')')) return false;
        var parts = type[8..^1].Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out precision) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out scale);
    }
}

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
            foreach (var model in models.FirstOrDefault(g => g.Key == module) ?? Enumerable.Empty<ModelTable>())
            {
                ExistingTable? existing;
                try { existing = exists ? await ReadAsync(db, model, ct) : null; }
                catch (DbException ex) { problems.Add($"model {model.Module}.{model.Slug}: {ex.Message}"); continue; }
                var (changes, refused) = ModelSchemaPlanner.Plan(model, existing);
                problems.AddRange(refused);
                planned.AddRange(changes);
                if (dryRun) continue;
                foreach (var change in changes)
                    if (await RunAsync(db, change, model.Version, ledger, problems, ct)) applied++;
                    else if (change.Change == "create-table") break;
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

    private static async Task<bool> RunAsync(PEMSDbContext db, SchemaChange change, int version, List<SchemaResult> ledger, List<string> problems, CancellationToken ct)
    {
        try
        {
            await RecordDb.ExecuteAsync(db, change.Sql, [], ct);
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

    private static async Task<ExistingTable?> ReadAsync(PEMSDbContext db, ModelTable model, CancellationToken ct)
    {
        var name = ModelSql.ObjectName(model.Module, model.Slug);
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [name], ct), CultureInfo.InvariantCulture) == 0) return null;
        var columns = await RecordDb.RowsAsync(db, ModelSql.Columns.Replace("@table", "@p0"), [name], ["name", "type", "max", "precision", "scale"], ct);
        var declared = columns.ToDictionary(c => (string)c["name"]!, c => RecordSql.Declared((string)c["type"]!, Convert.ToInt32(c["max"], CultureInfo.InvariantCulture), Convert.ToInt32(c["precision"], CultureInfo.InvariantCulture), Convert.ToInt32(c["scale"], CultureInfo.InvariantCulture)), StringComparer.OrdinalIgnoreCase);
        var indexes = (await RecordDb.RowsAsync(db, ModelSql.IndexNames, [name], ["name"], ct)).Select(r => (string)r["name"]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new ExistingTable(declared, indexes);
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

/// <summary>When a module or a model is published, its module's schema and tables are applied at once (additive only; problems are logged and kept in the ledger).</summary>
public sealed class ModelSchemaOnPublish(IServiceProvider services) : IDefinitionPublished
{
    public async Task PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (appKey != "core") return;
        if (DefinitionPublishScope.Current is not null) return;   // SCRUM-1257: a change set applies the schema of every module it touches once, after all its versions, and fails as a whole
        string module;
        if (kind == SlugKinds.Module && Slug.TryParseKey(kind, key, out var m, out _, out _)) module = m;
        else if (kind == SlugKinds.Model && Slug.TryParseKey(kind, key, out var mm, out _, out _)) module = mm;
        else return;
        await ModelSchemaApplier.ApplyModuleAsync(services, module, actor, ct);
    }
}
