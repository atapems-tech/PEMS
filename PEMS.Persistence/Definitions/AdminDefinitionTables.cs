using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

// SCRUM-1252 (W1-A of SCRUM-1250, design §3.4c, §3.4d "Transition"): the four definition kinds (module, model, screen, workflow) live in
// [admin].[module|model|screen|workflow], one row per slug with the published definition, and their history in [admin].[definition-version] and
// [admin].[definition-reference]. The tables are made by the general schema applier from the admin module's shipped models. The store reads these tables
// first and the old Definition tables as the fallback, so nothing that exists breaks. A publish of one of the four kinds is written to them (the writer
// below), and by an install (after the shipped definitions and the schema) every published definition of the four kinds that the tables do not have yet, or
// have older, is copied in. Only keys that are slug addresses are kept here (a module "m", a model "m.x", a screen "m.x.s" or "m.s", a workflow "m.x"); an
// old key such as the workflow "erm-approval" stays in the old tables.

/// <summary>A row of one of the four definition tables, as the store reads it.</summary>
public sealed record AdminDefinitionRow(string Kind, string Module, string? Model, string Slug, string PayloadJson, int Version,
    string? TitleJson, DateTime ChangedAtUtc)
{
    public string Key => PEMS.Application.Definitions.Slug.KeyOf(Kind, Module, Model, Slug) ?? Slug;

    public PublishedDefinition ToPublished() => new(Kind, Key, "core", Version, PayloadJson, AdminDefinitionTables.Hash(PayloadJson), TitleJson);
}

/// <summary>Plain ADO.NET on the connection (and the running transaction) of the context.</summary>
internal static class AdminDb
{
    public static async Task<T> RunAsync<T>(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, Func<DbCommand, Task<T>> body,
        CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            for (var i = 0; i < parameters.Count; i++)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = "@p" + i.ToString(CultureInfo.InvariantCulture);
                p.Value = parameters[i] ?? DBNull.Value;
                if (parameters[i] is DateTime) p.DbType = DbType.DateTime2;
                else if (parameters[i] is null or string) p.DbType = DbType.String;
                cmd.Parameters.Add(p);
            }
            return await body(cmd);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    public static Task<int> ExecuteAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => RunAsync(db, sql, parameters, c => c.ExecuteNonQueryAsync(ct), ct);

    public static Task<List<object?[]>> RowsAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => RunAsync(db, sql, parameters, async c =>
        {
            var rows = new List<object?[]>();
            await using var reader = await c.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var row = new object?[reader.FieldCount];
                for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }, ct);
}

/// <summary>The SQL of the four definition tables (SQL Server). Every name is a fixed slug; every value a parameter.</summary>
public static class AdminDefinitionTables
{
    /// <summary>True for the kinds kept in <c>[admin]</c>.</summary>
    public static bool Holds(string kind) => SlugKinds.DefinitionKinds.Contains(kind, StringComparer.Ordinal);

    public static string Table(string kind) => Holds(kind) ? $"[{Slug.AdminModule}].[{kind}]"
        : throw new ArgumentException($"'{kind}' is not kept in the admin tables.", nameof(kind));

    public static string Hash(string payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();

    /// <summary>The model column of a kind: a screen and a workflow have one, a module and a model do not.</summary>
    private static bool HasModel(string kind) => kind is SlugKinds.Screen or SlugKinds.Workflow;

    private static string Select(string kind) =>
        $"SELECT [module], {(HasModel(kind) ? "[model]" : "CAST(NULL AS nvarchar(60))")}, [slug], [payload], [version], [title], "
            + $"COALESCE([updated-at], [created-at]) FROM {Table(kind)}";

    /// <summary>The condition that finds the row of one item: a module by its slug, a model by module and slug, a screen by module, model (none for a
    /// module screen) and slug, a workflow by module and model.</summary>
    private static string Match(string kind) => kind switch
    {
        SlugKinds.Module => "[slug] = @p0",
        SlugKinds.Model => "[module] = @p0 AND [slug] = @p2",
        SlugKinds.Screen => "[module] = @p0 AND (([model] IS NULL AND @p1 IS NULL) OR [model] = @p1) AND [slug] = @p2",
        _ => "[module] = @p0 AND [model] = @p1",
    };

    private static string IfExists(string table, string sql) => $"IF OBJECT_ID(N'{table}', N'U') IS NOT NULL BEGIN {sql} END;";

    private static AdminDefinitionRow Row(string kind, object?[] r)
        => new(kind, (string)r[0]!, r[1] as string, (string)r[2]!, (string)r[3]!, Convert.ToInt32(r[4], CultureInfo.InvariantCulture), r[5] as string,
        r[6] is DateTime at ? at : DateTime.MinValue);

    /// <summary>The published row of one key, or null (no such row, the tables do not exist yet, or the database is not SQL Server).</summary>
    public static async Task<AdminDefinitionRow?> ReadAsync(PEMSDbContext db, string kind, string key, CancellationToken ct)
    {
        if (!Holds(kind) || !db.Database.IsSqlServer() || !Slug.TryParseKey(kind, key, out var module, out var model, out var slug)) return null;
        var sql = IfExists(Table(kind), $"{Select(kind).Replace("SELECT ", "SELECT TOP (1) ")} WHERE [is-active] = 1 AND {Match(kind)};");
        try { return (await AdminDb.RowsAsync(db, sql, [module, model, slug], ct)).Select(r => Row(kind, r)).FirstOrDefault(); }
        catch (DbException) { return null; }
    }

    /// <summary>Every published row of a kind (empty when the table does not exist yet or the database is not SQL Server).</summary>
    public static async Task<IReadOnlyList<AdminDefinitionRow>> ListAsync(PEMSDbContext db, string kind, CancellationToken ct)
    {
        if (!Holds(kind) || !db.Database.IsSqlServer()) return [];
        try
        {
            return (await AdminDb.RowsAsync(db, IfExists(Table(kind), Select(kind) + " WHERE [is-active] = 1;"), [], ct)).Select(r => Row(kind, r)).ToList();
        }
        catch (DbException) { return []; }
    }

    /// <summary>True when the four definition tables and the version and reference tables exist (the schema applier made them).</summary>
    public static async Task<bool> ReadyAsync(PEMSDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) return false;
        var names = SlugKinds.DefinitionKinds.Concat(new[] { "definition-version", "definition-reference" })
            .Select(k => $"OBJECT_ID(N'[{Slug.AdminModule}].[{k}]', N'U') IS NOT NULL");
        var rows = await AdminDb.RowsAsync(db, $"SELECT CASE WHEN {string.Join(" AND ", names)} THEN 1 ELSE 0 END;", [], ct);
        return rows.Count == 1 && Convert.ToInt32(rows[0][0], CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>What a published definition writes into the tables.</summary>
    public sealed record Published(string Kind, string Key, int Version, string PayloadJson, string ContentHash, string? TitleJson, bool IsSystem,
        bool IsCustomized, string? Summary,
        DateTime? PublishedAtUtc, string Actor, IReadOnlyList<DefinitionRef> References);

    /// <summary>
    /// Writes one published definition: the row of its slug (updated, or inserted), its version in <c>[admin].[definition-version]</c> (the version before
    /// it retired) and its references in <c>[admin].[definition-reference]</c>, in one transaction. False when the key is not a slug address (it stays in
    /// the old tables only).
    /// </summary>
    public static async Task<bool> WriteAsync(PEMSDbContext db, Published d, CancellationToken ct)
    {
        if (WriteCommand(d) is not { } command) return false;
        await AdminDb.ExecuteAsync(db, command.Sql, command.Parameters, ct);
        return true;
    }

    /// <summary>
    /// SCRUM-767: writes only the history of one published definition: its version in <c>[admin].[definition-version]</c> and its references. For a stored
    /// container that is not served as itself (a screen headed by a page, a model headed by a record type, a module without settings): its kind's table
    /// must not get a row (it would be served, and the start would retire it), but its change set is undone and exported by its version. False when the key
    /// is not a slug address.
    /// </summary>
    public static async Task<bool> WriteVersionAsync(PEMSDbContext db, Published d, CancellationToken ct)
    {
        if (VersionCommand(d) is not { } command) return false;
        await AdminDb.ExecuteAsync(db, command.Sql, command.Parameters, ct);
        return true;
    }

    /// <summary>The batch <see cref="WriteAsync"/> runs, with its parameters (@p0 module, @p1 model, @p2 slug, then the values); null when the key is not a
    /// slug address. Pure.</summary>
    public static (string Sql, IReadOnlyList<object?> Parameters)? WriteCommand(Published d) => Command(d, withRow: true);

    /// <summary>SCRUM-767: the batch <see cref="WriteVersionAsync"/> runs: the version and reference statements of <see cref="WriteCommand"/> alone.
    /// Pure.</summary>
    public static (string Sql, IReadOnlyList<object?> Parameters)? VersionCommand(Published d) => Command(d, withRow: false);

    private static (string Sql, IReadOnlyList<object?> Parameters)? Command(Published d, bool withRow)
    {
        if (!TryAddress(d.Kind, d.Key, d.PayloadJson, out var module, out var model, out var slug)) return null;
        var p = new List<object?> { module, model, slug };   // @p0 module, @p1 model, @p2 slug (the names Match uses)
        string P(object? value) { p.Add(value); return "@p" + (p.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var sb = new StringBuilder();
        sb.Append("BEGIN TRY BEGIN TRANSACTION; ");
        string actor;
        if (withRow) sb.Append(RowStatements(d, P, out actor));
        else actor = P(d.Actor);

        var kindParam = P(d.Kind);
        var version = P(d.Version);
        var sameItem = "[kind] = " + kindParam + " AND [module] = @p0 AND (([model] IS NULL AND @p1 IS NULL) OR [model] = @p1) AND [slug] = @p2";
        sb.Append($"UPDATE [admin].[definition-version] SET [status] = N'retired', [updated-at] = SYSUTCDATETIME(), [updated-by] = {actor} "
            + $"WHERE {sameItem} AND [status] = N'published' AND [version] <> {version}; ");
        sb.Append($"IF NOT EXISTS (SELECT 1 FROM [admin].[definition-version] WHERE {sameItem} AND [version] = {version}) ")
          .Append($"INSERT INTO [admin].[definition-version] ([kind], [module], [model], [slug], [version], [payload], [hash], [status], [summary], "
              + "[published-at], [published-by], [created-by]) ")
          .Append($"VALUES ({kindParam}, @p0, @p1, @p2, {version}, {P(d.PayloadJson)}, {P(d.ContentHash)}, N'published', {P(Cut(d.Summary, 500))}, "
              + $"{P(d.PublishedAtUtc ?? DateTime.UtcNow)}, {actor}, {actor}); ");
        sb.Append($"ELSE UPDATE [admin].[definition-version] SET [status] = N'published', [updated-at] = SYSUTCDATETIME(), [updated-by] = {actor} "
            + $"WHERE {sameItem} AND [version] = {version}; ");
        sb.Append($"DELETE FROM [admin].[definition-reference] WHERE {sameItem}; ");
        foreach (var r in d.References.Distinct().Take(500))
            sb.Append($"INSERT INTO [admin].[definition-reference] ([kind], [module], [model], [slug], [version], [to-kind], [to-key], [role], [created-by]) "
                + $"VALUES ({kindParam}, @p0, @p1, @p2, {version}, {P(Cut(r.ToKind, 40))}, {P(Cut(r.ToKey, 200))}, {P(Cut(r.Role, 40))}, {actor}); ");
        sb.Append("COMMIT TRANSACTION; END TRY BEGIN CATCH IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION; THROW; END CATCH;");
        return (sb.ToString(), p);
    }

    /// <summary>The statements that update or insert the row of the kind's own table; <paramref name="add"/> adds a parameter and gives its name,
    /// <paramref name="actor"/> is the one of the writer.</summary>
    private static string RowStatements(Published d, Func<object?, string> add, out string actor)
    {
        JsonObject payload;
        try { payload = JsonNode.Parse(d.PayloadJson) as JsonObject ?? []; }
        catch (JsonException) { payload = []; }
        string P(object? value) => add(value);
        var columns = new List<(string Column, string Param)>
        {
            ("[title]", P(d.TitleJson ?? "{}")), ("[origin]", P(d.IsSystem ? "system" : "customer")), ("[is-customized]", P(d.IsCustomized)),
            ("[payload]", P(d.PayloadJson)), ("[version]", P(d.Version)),
        };
        switch (d.Kind)
        {
            case SlugKinds.Module:
                columns.Add(("[order]", P(payload["order"] is JsonValue o && o.TryGetValue<int>(out var order) ? order : null)));
                columns.Add(("[is-enabled]", P(!(payload["enabled"] is JsonValue e && e.TryGetValue<bool>(out var on) && !on))));
                columns.Add(("[license]", P(Str(payload["license"]))));
                break;
            case SlugKinds.Model:
                columns.Add(("[workflow]", P(Str(payload["workflow"]))));
                break;
            case SlugKinds.Screen:
                columns.Add(("[purpose]", P(Str(payload["purpose"]) ?? "custom")));
                break;
        }
        var by = actor = P(d.Actor);
        var table = Table(d.Kind);
        var set = string.Join(", ", columns.Select(c => $"{c.Column} = {c.Param}"));
        var insertColumns = new List<string> { "[module]", "[slug]" };
        var insertValues = new List<string> { "@p0", "@p2" };
        if (HasModel(d.Kind)) { insertColumns.Add("[model]"); insertValues.Add("@p1"); }
        insertColumns.AddRange(columns.Select(c => c.Column));
        insertValues.AddRange(columns.Select(c => c.Param));

        return $"UPDATE {table} SET {set}, [is-active] = 1, [updated-at] = SYSUTCDATETIME(), [updated-by] = {by} WHERE {Match(d.Kind)}; "
            + $"IF @@ROWCOUNT = 0 INSERT INTO {table} ({string.Join(", ", insertColumns)}, [created-by]) VALUES ({string.Join(", ", insertValues)}, {by}); ";
    }

    /// <summary>
    /// The slugs of the row of one item as <see cref="WriteCommand"/> writes it (module, model, slug): from the key, and for a workflow its own slug from
    /// the payload when it has one. False when the kind is not kept here or the key is not a slug address. SCRUM-1257: the change set tracker writes a
    /// draft's version row under the same slugs, so the publish finds it.
    /// </summary>
    public static bool TryAddress(string kind, string key, string? payloadJson, out string module, out string? model, out string slug)
    {
        if (!Holds(kind) || !Slug.TryParseKey(kind, key, out module, out model, out slug)) { module = ""; model = null; slug = ""; return false; }
        if (kind != SlugKinds.Workflow || string.IsNullOrWhiteSpace(payloadJson)) return true;
        try { if (JsonNode.Parse(payloadJson) is JsonObject payload && Str(payload["slug"]) is { } own && Slug.IsValid(own)) slug = own; }
        catch (JsonException) { }
        return true;
    }

    /// <summary>Takes a row out of the published set (its old definition is no longer published); its history stays.</summary>
    public static async Task RetireAsync(PEMSDbContext db, string kind, string key, string actor, CancellationToken ct)
    {
        if (!Holds(kind) || !Slug.TryParseKey(kind, key, out var module, out var model, out var slug)) return;
        await AdminDb.ExecuteAsync(db,
            $"UPDATE {Table(kind)} SET [is-active] = 0, [updated-at] = SYSUTCDATETIME(), [updated-by] = @p3 WHERE {Match(kind)} AND [is-active] = 1;",
            [module, model, slug, actor], ct);
    }

    /// <summary>Tells every instance that the kind changed: the per-kind stamp the definition caches are checked against goes up, and this instance reads
    /// it again at once.</summary>
    public static async Task BumpStampAsync(PEMSDbContext db, DefinitionStore store, string kind, CancellationToken ct)
    {
        await AdminDb.ExecuteAsync(db,
            "UPDATE [DefinitionStamps] SET [Value] = [Value] + 1 WHERE [Kind] = @p0; "
                + "IF @@ROWCOUNT = 0 INSERT INTO [DefinitionStamps] ([Kind], [Value]) VALUES (@p0, 1);", [kind], ct);
        // a stamp this context tracks is now older than the row: forget it, so the next publish in the same scope reads the row again
        foreach (var entry in db.ChangeTracker.Entries<DefinitionStamp>().Where(e => e.Entity.Kind == kind).ToList()) entry.State = EntityState.Detached;
        store.Evict(kind);
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

/// <summary>
/// SCRUM-1252: a publish or a rollback of a module, model, screen or workflow is written to its <c>[admin]</c> table (the four kinds' writes go to the new
/// tables). Runs before the schema hook, so the schema applier reads the new model. A definition whose key is not a slug address, or a database without the
/// admin tables yet, is left to the old tables.
/// </summary>
public sealed class AdminDefinitionWriter(PEMSDbContext db, DefinitionStore store) : IDefinitionPublished
{
    public async Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (appKey != "core" || !AdminDefinitionTables.Holds(kind) || !Slug.TryParseKey(kind, key, out _, out _, out _) || !db.Database.IsSqlServer())
            return [];
        if (!await AdminDefinitionTables.ReadyAsync(db, ct)) return [];
        // SCRUM-1315: what the store serves under (kind, key): the container that holds it (its head), else its own row (never a container as itself)
        var held = (await store.SectionsAsync(ct)).Find(kind, key, appKey);
        var (rowKind, rowKey) = held is null ? (kind, key) : (held.ContainerKind, held.ContainerKey);
        var def = await db.Definitions.AsNoTracking().Include(d => d.PublishedVersion).ThenInclude(v => v!.References)
            .FirstOrDefaultAsync(d => d.AppKey == appKey && d.Kind == rowKind && d.Key == rowKey, ct);
        if (def?.PublishedVersion is not { } v) return [];
        // SCRUM-767: a container that is not served as itself: only its version, so its change set can be undone and exported; its kind's table gets no row
        if (held is null && DefinitionSections.IsStoredContainer(kind, v.PayloadJson))
            await AdminDefinitionTables.WriteVersionAsync(db, AdminDefinitionSync.From(def, v, actor), ct);
        else await AdminDefinitionTables.WriteAsync(db, held is null ? AdminDefinitionSync.From(def, v, actor)
            : AdminDefinitionSync.FromHeld(held, def, v, actor), ct);
        await AdminDefinitionTables.BumpStampAsync(db, store, kind, ct);
        return [];
    }
}

/// <summary>
/// SCRUM-1252: by an install and after a migrator package (after the shipped definitions and the schema): every published module, model, screen and
/// workflow of the old tables whose key is a slug address is copied into its <c>[admin]</c> table when the table does not have it, or has an older one; a
/// row whose old definition is no longer published is retired. A row written to the admin tables alone (later, by a change set) is never touched.
/// </summary>
public static class AdminDefinitionSync
{
    internal static AdminDefinitionTables.Published From(Definition def, DefinitionVersion v, string actor)
        => new(def.Kind, def.Key, v.VersionNumber, v.PayloadJson, v.ContentHash, def.TitleJson, def.Origin == DefinitionOrigin.System, def.IsCustomized,
            v.ChangeSummary, v.PublishedAtUtc, actor,
            v.References.Select(r => new DefinitionRef(r.ToKind, r.ToKey, r.Role)).ToList());

    /// <summary>SCRUM-1315: an old definition a stored container gives (its head, flat), written under its old kind and key with the container's version,
    /// origin and references.</summary>
    internal static AdminDefinitionTables.Published FromHeld(HeldDefinition held, Definition container, DefinitionVersion v, string actor)
        => new(held.Definition.Kind, held.Definition.Key, v.VersionNumber, held.Definition.PayloadJson, held.Definition.ContentHash,
            held.Definition.TitleJson ?? container.TitleJson,
            container.Origin == DefinitionOrigin.System, container.IsCustomized, v.ChangeSummary, v.PublishedAtUtc, actor,
                v.References.Select(r => new DefinitionRef(r.ToKind, r.ToKey, r.Role)).ToList());

    public static async Task<IReadOnlyList<string>> SyncAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) return problems;
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("AdminDefinitionSync");
        var store = services.GetRequiredService<DefinitionStore>();
        try { if (!await AdminDefinitionTables.ReadyAsync(db, ct)) return problems; }
        catch (DbException ex) { problems.Add("admin tables: " + ex.Message); return problems; }
        var copied = 0;
        // SCRUM-1315: the four kinds are stored as containers; what each admin table lists is what the store serves under the old kind and key: the
        // container's head, else the row itself
        var index = await store.SectionsAsync(ct);
        var containerKinds = DefinitionSections.ContainerKinds.ToList();
        var containers = (await db.Definitions.AsNoTracking().Include(d => d.PublishedVersion).ThenInclude(v => v!.References)
            .Where(d => d.AppKey == "core" && containerKinds.Contains(d.Kind) && d.PublishedVersionId != null)
                .ToListAsync(ct)).ToDictionary(d => (d.Kind, d.Key));
        foreach (var kind in SlugKinds.DefinitionKinds)
        {
            var changed = false;
            try
            {
                var admin = (await AdminDefinitionTables.ListAsync(db, kind, ct)).ToDictionary(r => r.Key, StringComparer.Ordinal);
                var items = await PublishedAsync(db, kind, index, containers, ct);
                foreach (var (key, published) in items)
                {
                    admin.TryGetValue(key, out var row);
                    if (published is null && row is null) continue;
                    if (published is null) { await AdminDefinitionTables.RetireAsync(db, kind, key, "system", ct); changed = true; continue; }
                    // the newer write wins: a row the admin tables already have at this content, or changed there after this version was published, stays
                    if (row is not null && (AdminDefinitionTables.Hash(row.PayloadJson) == published.ContentHash && row.Version == published.Version
                        || row.ChangedAtUtc > (published.PublishedAtUtc ?? DateTime.MinValue))) continue;
                    if (await AdminDefinitionTables.WriteAsync(db, published, ct)) { copied++; changed = true; }
                }
            }
            catch (DbException ex) { problems.Add($"admin {kind}: {ex.Message}"); }
            if (changed) await AdminDefinitionTables.BumpStampAsync(db, store, kind, ct);
        }
        if (copied > 0) log?.LogInformation("Admin tables: {Count} definitions of the four kinds copied from the definition tables.", copied);
        foreach (var p in problems) log?.LogError("Admin tables problem: {Problem}", p);
        return problems;
    }

    /// <summary>What the admin table of a kind lists: every old definition with its published content, from its container or its own row; null for one that
    /// is not published.</summary>
    private static async Task<Dictionary<string, AdminDefinitionTables.Published?>> PublishedAsync(PEMSDbContext db, string kind,
        DefinitionSectionIndex index, Dictionary<(string Kind, string Key), Definition> containers, CancellationToken ct)
    {
        var defs = await db.Definitions.AsNoTracking().Include(d => d.PublishedVersion).ThenInclude(v => v!.References)
            .Where(d => d.AppKey == "core" && d.Kind == kind).ToListAsync(ct);
        var items = new Dictionary<string, AdminDefinitionTables.Published?>(StringComparer.Ordinal);
        foreach (var def in defs.Where(d => Slug.TryParseKey(kind, d.Key, out _, out _, out _)))
            items[def.Key] = def.PublishedVersion is { } own && !DefinitionSections.IsStoredContainer(kind, own.PayloadJson)
                ? From(def, own, own.PublishedBy ?? "system") : null;
        foreach (var held in index.All.Where(h => h.Definition.Kind == kind && h.Definition.AppKey == "core"
            && Slug.TryParseKey(kind, h.Definition.Key, out _, out _, out _)))
            if (containers.TryGetValue((held.ContainerKind, held.ContainerKey), out var container) && container.PublishedVersion is { } cv)
                items[held.Definition.Key] = FromHeld(held, container, cv, cv.PublishedBy ?? "system");
        return items;
    }
}
