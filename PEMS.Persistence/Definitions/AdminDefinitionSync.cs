using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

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
