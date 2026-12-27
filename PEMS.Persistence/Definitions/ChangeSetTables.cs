using System.Data.Common;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

// SCRUM-1257 (W2-A of SCRUM-1250, design §3.4a, §3.4c): the change sets live in [admin].[change-set] (name, owner, status open, ready, published or undone,
// who published and when) and their drafts are the rows of [admin].[definition-version] that name the set in [change-set]. Both tables are made by the
// general schema applier from the admin module's shipped models. Every name below is a fixed slug; every value is a parameter.

/// <summary>A change set as the pages show it; <see cref="Items"/> is the number of definition versions it holds.</summary>
public sealed record ChangeSetRow(int Id, string Name, string? Description, string Owner, string Status, string? PublishedBy, DateTime? PublishedAt,
    DateTime CreatedAt, int Items);

/// <summary>One definition version of a change set: a draft until the set is published, then the published (later retired) version.</summary>
public sealed record ChangeSetItem(int Id, string Kind, string Module, string? Model, string Slug, int Version, string Status, string PayloadJson, string Hash,
    string? Summary, string? CreatedBy,
    DateTime CreatedAt, string? PublishedBy, DateTime? PublishedAt)
{
    /// <summary>The key of the definition in the store (<c>m</c>, <c>m.x</c>, <c>m.x.s</c> or <c>m.s</c>, a workflow <c>m.x</c>).</summary>
    public string Key => PEMS.Application.Definitions.Slug.KeyOf(Kind, Module, Model, Slug) ?? Slug;

    /// <summary>The reference of the definition in the workbench, <c>core:kind:key</c>.</summary>
    public string Reference => $"core:{Kind}:{Key}";
}

/// <summary>The SQL of the change sets (SQL Server only).</summary>
public static class ChangeSetTables
{
    public const string SetTable = "[admin].[change-set]";
    public const string VersionTable = "[admin].[definition-version]";

    /// <summary>The order in which the kinds of a set are published: a module before its models, a model before its workflow and screens.</summary>
    public static int Order(string kind) => kind switch { SlugKinds.Module => 0, SlugKinds.Model => 1, SlugKinds.Workflow => 2, _ => 3 };

    /// <summary>The condition that finds the version rows of one item (@p0 kind, @p1 module, @p2 model, @p3 slug).</summary>
    private const string SameItem = "[kind] = @p0 AND [module] = @p1 AND (([model] IS NULL AND @p2 IS NULL) OR [model] = @p2) AND [slug] = @p3";

    /// <summary>True when the change set and version tables exist (the schema applier made them).</summary>
    public static async Task<bool> ReadyAsync(PEMSDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) return false;
        var rows = await AdminDb.RowsAsync(db,
            $"SELECT CASE WHEN OBJECT_ID(N'{SetTable}', N'U') IS NOT NULL AND OBJECT_ID(N'{VersionTable}', N'U') IS NOT NULL THEN 1 ELSE 0 END;", [], ct);
        return rows.Count == 1 && Convert.ToInt32(rows[0][0], CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>The name a set gets when it is made for its owner: the owner and the day.</summary>
    public static string DefaultName(string owner, DateTime utcNow) => $"{owner} {utcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    /// <summary>The batch that finds the owner's open set or makes one (@p0 owner, @p1 name), in one transaction so two saves at once make one set; it
    /// answers the id.</summary>
    public const string OpenSetSql = """
        BEGIN TRY BEGIN TRANSACTION;
        DECLARE @id int;
        SELECT TOP (1) @id = [id] FROM [admin].[change-set] WITH (UPDLOCK, HOLDLOCK)
          WHERE [owner] = @p0 AND [status] = N'open' AND [is-active] = 1 ORDER BY [id] DESC;
        IF @id IS NULL BEGIN INSERT INTO [admin].[change-set] ([name], [owner], [status], [created-by]) VALUES (@p1, @p0, N'open', @p0);
          SET @id = CAST(SCOPE_IDENTITY() AS int); END
        COMMIT TRANSACTION;
        SELECT @id;
        END TRY BEGIN CATCH IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION; THROW; END CATCH;
        """;

    /// <summary>The open change set of <paramref name="owner"/>; a new one when the owner has none (design §3.4a: every edit goes into an open set).</summary>
    public static async Task<int> OpenSetOfAsync(PEMSDbContext db, string owner, CancellationToken ct)
    {
        var rows = await AdminDb.RowsAsync(db, OpenSetSql, [owner, DefaultName(owner, DateTime.UtcNow)], ct);
        return rows.Count > 0 && rows[0][0] is { } id ? Convert.ToInt32(id, CultureInfo.InvariantCulture)
            : throw new InvalidOperationException("No change set was found or made.");
    }

    /// <summary>
    /// The batch that keeps the draft row of one item in step (@p0..@p3 the item, @p4 version, @p5 payload, @p6 hash, @p7 summary, @p8 change set, @p9
    /// actor, @p10 the status draft): the draft row is updated or inserted,
    /// and a set that was ready to publish is open again (its content changed, so it is checked again).
    /// </summary>
    public const string TrackSql = """
        UPDATE [admin].[definition-version] SET [payload] = @p5, [hash] = @p6, [summary] = @p7, [change-set] = @p8, [updated-at] = SYSUTCDATETIME(),
          [updated-by] = @p9
          WHERE [kind] = @p0 AND [module] = @p1 AND (([model] IS NULL AND @p2 IS NULL) OR [model] = @p2) AND [slug] = @p3
            AND [version] = @p4 AND [status] = @p10;
        IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM [admin].[definition-version]
          WHERE [kind] = @p0 AND [module] = @p1 AND (([model] IS NULL AND @p2 IS NULL) OR [model] = @p2) AND [slug] = @p3 AND [version] = @p4)
          INSERT INTO [admin].[definition-version] ([kind], [module], [model], [slug], [version], [payload], [hash], [status], [change-set], [summary],
            [created-by])
          VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p10, @p8, @p7, @p9);
        UPDATE [admin].[change-set] SET [status] = N'open', [updated-at] = SYSUTCDATETIME(), [updated-by] = @p9 WHERE [id] = @p8 AND [status] = N'ready';
        """;

    /// <summary>
    /// Links a saved draft of the four kinds to a change set: the set its draft row already names, else the open set of the author (made when there is
    /// none). A discarded draft leaves its set. False when the definition is not one of the four kinds with a slug address (an old key stays outside the
    /// change sets).
    /// </summary>
    public static async Task<bool> TrackAsync(PEMSDbContext db, DefinitionDraft d, CancellationToken ct)
    {
        if (d.AppKey != "core" || !AdminDefinitionTables.TryAddress(d.Kind, d.Key, d.PayloadJson, out var module, out var model, out var slug)) return false;
        if (d.Discarded)
        {
            await AdminDb.ExecuteAsync(db, $"DELETE FROM {VersionTable} WHERE {SameItem} AND [version] = @p4 AND [status] = @p5;",
                [d.Kind, module, model, slug, d.Version, ChangeSetItemStatus.Draft], ct);
            return true;
        }
        var existing = await AdminDb.RowsAsync(db, $"SELECT TOP (1) [change-set], [status] FROM {VersionTable} WHERE {SameItem} AND [version] = @p4;",
            [d.Kind, module, model, slug, d.Version], ct);
        if (existing.Count > 0 && existing[0][1] as string != ChangeSetItemStatus.Draft) return true;   // the version was published already; nothing to link
        var set = existing.Count > 0 && existing[0][0] is { } linked ? Convert.ToInt32(linked, CultureInfo.InvariantCulture)
            : await OpenSetOfAsync(db, d.Actor, ct);
        await AdminDb.ExecuteAsync(db, TrackSql, [d.Kind, module, model, slug, d.Version, d.PayloadJson, d.ContentHash, Cut(d.Summary, 500), set, d.Actor,
            ChangeSetItemStatus.Draft], ct);
        return true;
    }

    /// <summary>SCRUM-1261: the change set that holds the draft row of one item (its version <paramref name="version"/>), or null when no set holds
    /// it.</summary>
    public static async Task<int?> SetOfDraftAsync(PEMSDbContext db, string kind, string key, string? payloadJson, int version, CancellationToken ct)
    {
        if (!AdminDefinitionTables.TryAddress(kind, key, payloadJson, out var module, out var model, out var slug)) return null;
        var rows = await AdminDb.RowsAsync(db, $"SELECT TOP (1) [change-set] FROM {VersionTable} WHERE {SameItem} AND [version] = @p4 AND [status] = @p5;",
            [kind, module, model, slug, version, ChangeSetItemStatus.Draft], ct);
        return rows.Count > 0 && rows[0][0] is { } set ? (int?)Convert.ToInt32(set, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// The batch that gives one draft (@p0 its row) a set of its own (@p1 name, @p2 owner, @p3 the status draft) and answers the id. The set is ready and
    /// not open, so a draft saved meanwhile never joins it.
    /// </summary>
    public const string TakeOutSql = """
        BEGIN TRY BEGIN TRANSACTION;
        DECLARE @id int;
        INSERT INTO [admin].[change-set] ([name], [owner], [status], [created-by]) VALUES (@p1, @p2, N'ready', @p2); SET @id = CAST(SCOPE_IDENTITY() AS int);
        UPDATE [admin].[definition-version] SET [change-set] = @id, [updated-at] = SYSUTCDATETIME(), [updated-by] = @p2 WHERE [id] = @p0 AND [status] = @p3;
        COMMIT TRANSACTION;
        SELECT @id;
        END TRY BEGIN CATCH IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION; THROW; END CATCH;
        """;

    /// <summary>SCRUM-1420: one draft leaves its set for a set of its own, to be published without the others.</summary>
    public static async Task<int> TakeOutAsync(PEMSDbContext db, ChangeSetItem draft, string actor, CancellationToken ct)
        => Convert.ToInt32((await AdminDb.RowsAsync(db, TakeOutSql, [draft.Id, DefaultName(draft.Reference, DateTime.UtcNow), actor, ChangeSetItemStatus.Draft],
            ct))[0][0], CultureInfo.InvariantCulture);

    /// <summary>The draft goes back to the set it was taken from (it could not be published alone); its own set, empty again, goes.</summary>
    public static Task PutBackAsync(PEMSDbContext db, int own, int back, CancellationToken ct)
        => AdminDb.ExecuteAsync(db, $"UPDATE {VersionTable} SET [change-set] = @p1 WHERE [change-set] = @p0; DELETE FROM {SetTable} WHERE [id] = @p0;",
            [own, back], ct);

    private const string SetColumns = "s.[id], s.[name], s.[description], s.[owner], s.[status], s.[published-by], s.[published-at], s.[created-at], " +
        "(SELECT COUNT(*) FROM [admin].[definition-version] v WHERE v.[change-set] = s.[id] AND v.[is-active] = 1)";

    private static ChangeSetRow SetRow(object?[] r) => new(Convert.ToInt32(r[0], CultureInfo.InvariantCulture), r[1] as string ?? "", r[2] as string,
        r[3] as string ?? "", r[4] as string ?? "",
        r[5] as string, r[6] as DateTime?, r[7] is DateTime at ? at : DateTime.MinValue, Convert.ToInt32(r[8], CultureInfo.InvariantCulture));

    /// <summary>The change sets, newest first; <paramref name="status"/> and <paramref name="owner"/> narrow them when given.</summary>
    public static async Task<IReadOnlyList<ChangeSetRow>> ListAsync(PEMSDbContext db, string? status, string? owner, CancellationToken ct)
    {
        if (!await ReadyAsync(db, ct)) return [];
        var sql = $"SELECT {SetColumns} FROM {SetTable} s WHERE s.[is-active] = 1 AND (@p0 IS NULL OR s.[status] = @p0) AND (@p1 IS NULL OR s.[owner] = @p1) "
            + "ORDER BY s.[id] DESC;";
        return (await AdminDb.RowsAsync(db, sql, [Blank(status), Blank(owner)], ct)).Select(SetRow).ToList();
    }

    public static async Task<ChangeSetRow?> GetAsync(PEMSDbContext db, int id, CancellationToken ct)
    {
        if (!await ReadyAsync(db, ct)) return null;
        return (await AdminDb.RowsAsync(db, $"SELECT {SetColumns} FROM {SetTable} s WHERE s.[id] = @p0 AND s.[is-active] = 1;", [id], ct))
            .Select(SetRow).FirstOrDefault();
    }

    /// <summary>The versions of a set in publishing order (modules, models, workflows, screens).</summary>
    public static async Task<IReadOnlyList<ChangeSetItem>> ItemsAsync(PEMSDbContext db, int id, CancellationToken ct)
    {
        if (!await ReadyAsync(db, ct)) return [];
        var sql = $"SELECT [id], [kind], [module], [model], [slug], [version], [status], [payload], [hash], [summary], [created-by], [created-at], "
            + $"[published-by], [published-at] FROM {VersionTable} " +
                  "WHERE [change-set] = @p0 AND [is-active] = 1 "
                      + "ORDER BY CASE [kind] WHEN N'module' THEN 0 WHEN N'model' THEN 1 WHEN N'workflow' THEN 2 ELSE 3 END, "
                      + "[module], [model], [slug], [version];";
        return (await AdminDb.RowsAsync(db, sql, [id], ct))
            .Select(r => new ChangeSetItem(Convert.ToInt32(r[0], CultureInfo.InvariantCulture), r[1] as string ?? "", r[2] as string ?? "", r[3] as string,
            r[4] as string ?? "", Convert.ToInt32(r[5], CultureInfo.InvariantCulture), r[6] as string ?? "", r[7] as string ?? "{}", r[8] as string
                ?? "", r[9] as string, r[10] as string,
            r[11] is DateTime at ? at : DateTime.MinValue, r[12] as string, r[13] as DateTime?)).ToList();
    }

    /// <summary>The definition rows the items name (the ones that exist), read at once: what a check, a preview, a publish and an undo of the set work
    /// on.</summary>
    public static async Task<Dictionary<(string Kind, string Key), int>> DefinitionsOfAsync(PEMSDbContext db, IReadOnlyCollection<ChangeSetItem> items,
        CancellationToken ct)
    {
        var named = items.Select(i => (i.Kind, i.Key)).ToHashSet();
        var keys = named.Select(n => n.Key).Distinct().ToList();
        var rows = await db.Definitions.AsNoTracking().Where(d => d.AppKey == "core" && keys.Contains(d.Key))
            .Select(d => new { d.Kind, d.Key, d.DefinitionId }).ToListAsync(ct);
        return rows.Where(r => named.Contains((r.Kind, r.Key))).ToDictionary(r => (r.Kind, r.Key), r => r.DefinitionId);
    }

    /// <summary>The update that moves a set from one of <paramref name="from"/> to <paramref name="to"/>; a publish also names who published it and when.
    /// Pure.</summary>
    public static (string Sql, IReadOnlyList<object?> Parameters) StatusCommand(int id, IReadOnlyList<string> from, string to, string actor)
    {
        var p = new List<object?> { id, to, actor };
        var sb = new StringBuilder($"UPDATE {SetTable} SET [status] = @p1, [updated-at] = SYSUTCDATETIME(), [updated-by] = @p2");
        if (to == ChangeSetStatus.Published) sb.Append(", [published-by] = @p2, [published-at] = SYSUTCDATETIME()");
        sb.Append(" WHERE [id] = @p0 AND [is-active] = 1 AND [status] IN (");
        sb.Append(string.Join(", ", from.Select(f => { p.Add(f); return "@p" + (p.Count - 1).ToString(CultureInfo.InvariantCulture); })));
        sb.Append(");");
        return (sb.ToString(), p);
    }

    /// <summary>Moves a set to <paramref name="to"/> when it is in one of <paramref name="from"/>; false when it was not (another person moved it
    /// first).</summary>
    public static async Task<bool> SetStatusAsync(PEMSDbContext db, int id, IReadOnlyList<string> from, string to, string actor, CancellationToken ct)
    {
        var (sql, parameters) = StatusCommand(id, from, to, actor);
        return await AdminDb.ExecuteAsync(db, sql, parameters, ct) == 1;
    }

    /// <summary>
    /// The undo of a definition a change set published first (it had no published version before): it is published no more, in the old tables and in its
    /// <c>[admin]</c> row; its versions stay
    /// (the history). The table of a model stays with its data. False when it has no published version.
    /// </summary>
    public static async Task<bool> UnpublishAsync(PEMSDbContext db, DefinitionStore store, string kind, string key, string actor, CancellationToken ct)
    {
        var def = await db.Definitions.Include(d => d.PublishedVersion).FirstOrDefaultAsync(d => d.AppKey == "core" && d.Kind == kind && d.Key == key, ct);
        if (def?.PublishedVersion is not { } published) return false;
        published.Status = DefinitionStatus.Retired;
        published.RetiredAtUtc = DateTime.UtcNow;
        def.PublishedVersion = null;
        def.PublishedVersionId = null;
        db.Entry(def).Property(d => d.Revision).OriginalValue = def.Revision;
        def.Revision++;
        await db.SaveChangesAsync(ct);
        if (AdminDefinitionTables.TryAddress(kind, key, published.PayloadJson, out var module, out var model, out var slug))
            await AdminDb.ExecuteAsync(db,
                $"UPDATE {VersionTable} SET [status] = @p5, [updated-at] = SYSUTCDATETIME(), [updated-by] = @p4 WHERE {SameItem} AND [status] = @p6;",
                [kind, module, model, slug, actor, ChangeSetItemStatus.Retired, ChangeSetItemStatus.Published], ct);
        await AdminDefinitionTables.RetireAsync(db, kind, key, actor, ct);
        await AdminDefinitionTables.BumpStampAsync(db, store, kind, ct);
        return true;
    }

    /// <summary>A new name and description of an open or ready set.</summary>
    public static async Task<bool> RenameAsync(PEMSDbContext db, int id, string name, string? description, string actor, CancellationToken ct)
        => await AdminDb.ExecuteAsync(db,
            $"UPDATE {SetTable} SET [name] = @p1, [description] = @p2, [updated-at] = SYSUTCDATETIME(), [updated-by] = @p3 "
                + "WHERE [id] = @p0 AND [is-active] = 1 AND [status] IN (N'open', N'ready');",
            [id, Cut(name.Trim(), 200), Cut(Blank(description), 2000), actor], ct) == 1;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

/// <summary>
/// SCRUM-1257: a saved draft of a module, model, screen or workflow goes into a change set (the one its draft row names, else the author's open set, made
/// when there is none); a discarded draft leaves it. The drafts an undo makes inside <see cref="DefinitionPublishScope"/> are not put into a set. A
/// database without the admin tables yet is left alone.
/// </summary>
public sealed class ChangeSetDraftTracker(PEMSDbContext db, ILogger<ChangeSetDraftTracker>? log = null) : IDefinitionDrafted
{
    public async Task DraftedAsync(DefinitionDraft draft, CancellationToken ct = default)
    {
        if (DefinitionPublishScope.Current is not null || draft.AppKey != "core" || !AdminDefinitionTables.Holds(draft.Kind) || !db.Database.IsSqlServer())
            return;
        try
        {
            if (!await ChangeSetTables.ReadyAsync(db, ct)) return;
            await ChangeSetTables.TrackAsync(db, draft, ct);
        }
        catch (DbException ex) { log?.LogError(ex, "The draft {Kind} {Key} could not be linked to a change set.", draft.Kind, draft.Key); }
    }
}
