using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>What the start takes out of publication: the definitions the package no longer ships. Nothing is deleted.</summary>
public sealed partial class DefinitionService
{
    /// <summary>
    /// A container an earlier version of the product shipped and this one does not
    /// (the shared screens of the module core, whose members the module containers took over) is archived: Retired, no longer published,
    /// nothing deleted. Only a row that is the product's and untouched (Origin System, not customized, published as it was shipped, no open draft) and that
    /// the product moved: another published container serves a definition it holds. What it still served alone the product gave up; a definition of the
    /// customer that uses such a part keeps it published, and so does holding nothing that moved. A row that does not pass is named in
    /// <paramref name="kept"/>. Idempotent.
    /// </summary>
    public async Task<int> ArchiveUnshippedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? kept = null)
    {
        if (package.Count == 0) return 0;   // no package says nothing about what is no longer shipped
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        var rows = await _db.Definitions.AsNoTracking().Where(OfFourKinds).Where(d => d.Origin == DefinitionOrigin.System
            && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey, Untouched = !d.IsCustomized && d.PublishedVersionId == d.ShippedVersionId
                && !d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated) }).ToListAsync(ct);
        rows.RemoveAll(d => shipped.Contains((d.Kind, d.AppKey, d.Key)));
        // what a shipped container holds too is served from that one, whichever key comes first
        var index = await DefinitionStore.BuildSectionsAsync(_db, ct, rows.Where(d => d.Untouched).Select(d => (d.AppKey, d.Kind, d.Key)).ToHashSet());
        var used = (await _db.DefinitionReferences.AsNoTracking().Where(r => r.FromVersion!.Definition!.IsCustomized
            || r.FromVersion.Definition.Origin == DefinitionOrigin.Customer).Select(r => new { r.ToKind, r.ToKey }).Distinct().ToListAsync(ct))
            .Select(r => (r.ToKind, r.ToKey)).ToHashSet();
        var needed = index.All.Where(h => used.Contains((h.Definition.Kind, h.Definition.Key)))
            .Select(h => (h.ContainerKind, h.ContainerAppKey, h.ContainerKey)).ToHashSet();
        rows.RemoveAll(d => !index.IsContainer(d.Kind, d.Key, d.AppKey));
        var ids = rows.Where(d => d.Untouched && !needed.Contains((d.Kind, d.AppKey, d.Key))).Select(d => d.DefinitionId).ToList();
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var archived = await ArchiveRowsAsync(ids, (def, version) => !def.IsCustomized && def.Origin == DefinitionOrigin.System
            && JsonNode.Parse(version.PayloadJson) is JsonObject payload
            && DefinitionSections.Expand(def.Kind, def.Key, payload, index.Pieces).Definitions.Any(d => index.Find(d.Kind, d.Key, d.AppKey ?? def.AppKey)
                is { } held && (held.ContainerKind, held.ContainerKey) != (def.Kind, def.Key)) && gone.Add($"{def.Kind} {def.Key}"), ct);
        foreach (var name in rows.Select(d => $"{d.Kind} {d.Key}").Where(n => !gone.Contains(n))) kept?.Add(name);
        return archived;
    }

    public async Task<bool> UnpublishAsync(int id, CancellationToken ct = default) => await ArchiveRowsAsync([id], (_, _) => true, ct) == 1;

    private async Task<int> ArchiveRowsAsync(IReadOnlyList<int> ids, Func<Definition, DefinitionVersion, bool> may, CancellationToken ct)
    {
        var archived = 0;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in ids.Chunk(200))
        {
            var rows = await _db.Definitions.Include(d => d.PublishedVersion).Where(d => batch.Contains(d.DefinitionId)).ToListAsync(ct);
            var now = _clock.GetUtcNow().UtcDateTime;
            foreach (var def in rows.Where(d => d.PublishedVersion is { } version && may(d, version)))
            {
                Unpublish(def, now);
                touched.Add(def.Kind);
                archived++;
            }
            await _db.SaveChangesAsync(ct);
            _db.ChangeTracker.Clear();
        }
        foreach (var kind in touched) await SaveStampAsync(kind, ct);
        _db.ChangeTracker.Clear();
        return archived;
    }

    private async Task SaveStampAsync(string kind, CancellationToken ct)
    {
        await BumpStampAsync(kind, ct);
        await _db.SaveChangesAsync(ct);
        _store.Evict(kind);
    }
}
