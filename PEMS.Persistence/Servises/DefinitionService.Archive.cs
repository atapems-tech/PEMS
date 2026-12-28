using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>What the start takes out of publication: the definitions the package no longer ships. Nothing is deleted.</summary>
public sealed partial class DefinitionService
{
    /// <summary>
    /// A container an earlier version of the product shipped and this one does not is archived: Retired, no longer published, nothing deleted. Only a row
    /// that is the product's and untouched (Origin System, not customized, published as it was shipped, no open draft); a definition of the customer that names
    /// a part no other container serves keeps it published. A row that does not pass is named in <paramref name="kept"/>. Idempotent.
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
        // a name the definition of the customer does not write is one the engine gives by itself, and an old part of that name would stand in front of it
        var used = (await _db.DefinitionReferences.AsNoTracking().Where(r => (r.FromVersion!.Definition!.IsCustomized
            || r.FromVersion.Definition.Origin == DefinitionOrigin.Customer) && (r.FromVersionId == r.FromVersion.Definition.PublishedVersionId
            || r.FromVersion.Status == DefinitionStatus.Draft || r.FromVersion.Status == DefinitionStatus.Validated)
            && r.FromVersion.PayloadJson.Contains(r.ToKey)).Select(r => new { r.ToKind, r.ToKey }).Distinct().ToListAsync(ct))
            .Select(r => (r.ToKind, r.ToKey)).ToHashSet();
        var needed = index.All.Where(h => used.Contains((h.Definition.Kind, h.Definition.Key)))
            .Select(h => (h.ContainerKind, h.ContainerAppKey, h.ContainerKey)).ToHashSet();
        var gone = rows.Where(d => d.Untouched && !needed.Contains((d.Kind, d.AppKey, d.Key))).ToList();
        foreach (var d in rows.Except(gone)) kept?.Add($"{d.Kind} {d.Key}");
        return await ArchiveRowsAsync(gone.Select(d => d.DefinitionId).ToList(), ct);
    }

    public async Task<bool> UnpublishAsync(int id, CancellationToken ct = default) => await ArchiveRowsAsync([id], ct) == 1;

    private async Task<int> ArchiveRowsAsync(IReadOnlyList<int> ids, CancellationToken ct)
    {
        var archived = 0;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in ids.Chunk(200))
        {
            var rows = await _db.Definitions.Include(d => d.PublishedVersion).Where(d => batch.Contains(d.DefinitionId)).ToListAsync(ct);
            var now = _clock.GetUtcNow().UtcDateTime;
            foreach (var def in rows.Where(d => d.PublishedVersion is not null))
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
