using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>What a customer changed in a definition moves along when the product holds it in another container (<see cref="MovedMembers"/>).</summary>
public sealed partial class DefinitionService
{
    private sealed record CustomizedRow(int Id, StoredContainer Stored, string? ShippedJson);

    public async Task<MovedMembersResult> CarryMovedAsync(IReadOnlyList<ShippedDefinition> package, string actor, CancellationToken ct = default)
    {
        var (carried, left) = (new List<string>(), new List<string>());
        var rows = await _db.Definitions.AsNoTracking().Where(OfFourKinds)
            .Where(d => d.PublishedVersionId != null && d.Origin == DefinitionOrigin.System
                && (d.IsCustomized || d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated)))
            .Select(d => new CustomizedRow(d.DefinitionId,
                new StoredContainer(d.Kind, d.Key, d.AppKey, d.PublishedVersion!.VersionNumber, d.PublishedVersion.PayloadJson, d.TitleJson, d.DescriptionJson),
                d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId).Select(v => v.PayloadJson).FirstOrDefault())).ToListAsync(ct);
        if (package.Count == 0 || rows.Count == 0) return new(carried, left);

        var product = DefinitionSectionIndex.Build(package.Select(p => new StoredContainer(p.Kind, p.Key, p.AppKey, 1, p.PayloadJson,
            p.TitleJson, p.DescriptionJson)));
        var moved = rows.SelectMany(r => MovedMembers.Changed(r.Stored, r.ShippedJson, product).Select(m => (Row: r.Stored, Member: m))).ToList();
        foreach (var target in moved.GroupBy(m => (m.Member.Now.ContainerKind, m.Member.Now.ContainerAppKey, m.Member.Now.ContainerKey)))
            await CarryIntoAsync(target.Key, target.ToList(), actor, carried, left, ct);
        await TakeOutMovedAsync(rows, product, actor, left, ct);
        _db.ChangeTracker.Clear();
        return new(carried, left);
    }

    public async Task<MovedMembersResult> CarryAsync(StoredContainer from, MovedMember member, string actor, CancellationToken ct = default)
    {
        var (carried, left) = (new List<string>(), new List<string>());
        await CarryIntoAsync((member.Now.ContainerKind, member.Now.ContainerAppKey, member.Now.ContainerKey), [(from, member)], actor, carried, left, ct);
        _db.ChangeTracker.Clear();
        return new(carried, left);
    }

    /// <summary>Publishes a container of the package with the members the customer changed where they stood before; each one that does not fit is left out
    /// and told.</summary>
    private async Task CarryIntoAsync((string Kind, string AppKey, string Key) target,
        List<(StoredContainer Row, MovedMember Member)> moved, string actor, List<string> carried, List<string> left, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        var (kind, appKey, key) = target;
        var def = await _db.Definitions.Include(d => d.Versions).FirstOrDefaultAsync(d => d.AppKey == appKey && d.Kind == kind && d.Key == key, ct);
        var shipped = def is { Origin: DefinitionOrigin.System } && ShippedOf(def) is { } product ? ServedDefinitions.Parse(product.PayloadJson) : null;
        var mine = def?.PublishedVersion is { } current ? ServedDefinitions.Parse(current.PayloadJson) : null;
        string? merged = null;
        var fits = new List<string>();
        foreach (var (row, member) in moved)
        {
            var name = $"{row.Kind} {row.Key}: {member.Kind} {member.Key}";
            var reason = shipped is null || mine is null ? "its new container is not the product's." : member.Mine is null
                ? "it was removed there, and the product's is served." : null;
            var (trial, payload) = ((JsonObject?)mine?.DeepClone(), (string?)null);
            reason ??= MovedMembers.Put(kind, key, trial!, shipped!, member.Mine!)
                ?? ProblemOf(kind, payload = DefinitionMembers.Upgrade(kind, key, shipped, trial!, shipped!).PayloadJson);
            if (reason is not null) { left.Add($"{name} (now in {kind} {key}): {reason}"); continue; }
            (mine, merged) = (trial, payload);
            fits.Add(name);
        }
        if (merged is null || !await PublishUpdateAsync(def!, def!.PublishedVersion!, merged,
            UpdateSummary + ": customized before the move: " + string.Join(", ", fits), actor, Clock.UtcNow, ct)) return;
        _store.Evict(kind);
        carried.AddRange(fits.Select(name => $"{name} (now in {kind} {key})"));
    }

    private string? ProblemOf(string kind, string? payloadJson)
        => payloadJson is null || Canonicalize(payloadJson, out _) is not { } canonical ? "it does not fit into its new container."
            : Check(kind, canonical).Select(e => $"{e.Pointer} {e.Message}").FirstOrDefault();

    /// <summary>The rows lose what another container holds now, so a second run finds nothing; a row that holds nothing else is archived. Every version
    /// stays in the history.</summary>
    private async Task TakeOutMovedAsync(IReadOnlyList<CustomizedRow> rows, DefinitionSectionIndex product, string actor, List<string> left,
        CancellationToken ct)
    {
        var empty = new List<int>();
        foreach (var (id, row, shippedJson) in rows)
        {
            var rest = MovedMembers.Rest(row, product);
            if (rest == row.PayloadJson) continue;
            if (rest is null)
            {
                empty.Add(id);
                left.AddRange(DefinitionMembers.Changed(row.Kind, row.Key, shippedJson, row.PayloadJson)
                    .Where(c => shippedJson is not null && MenuSection.Holds((c.After ?? c.Before)!)
                        && MovedMembers.Elsewhere(row, (c.After ?? c.Before)!, product) is null)
                    .Select(_ => $"{row.Kind} {row.Key}: its place in the menu: the product's is served."));
                continue;
            }
            _db.ChangeTracker.Clear();
            var def = await _db.Definitions.Include(d => d.Versions).FirstAsync(d => d.DefinitionId == id, ct);
            if (await PublishUpdateAsync(def, def.PublishedVersion!, rest, UpdateSummary + ": other containers hold what is no longer here", actor,
                Clock.UtcNow, ct)) _store.Evict(row.Kind);
        }
        await ArchiveRowsAsync(empty, ct);
        // an open draft of a row that holds nothing any more is not worked on either
        var drafts = await _db.DefinitionVersions.Include(v => v.Definition).Where(v => empty.Contains(v.DefinitionId)
            && (v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated)).ToListAsync(ct);
        foreach (var draft in drafts)
        {
            (draft.Status, draft.RetiredAtUtc) = (DefinitionStatus.Retired, Clock.UtcNow);
            left.Add($"{draft.Definition!.Kind} {draft.Definition.Key}: its open draft.");
        }
        await _db.SaveChangesAsync(ct);
    }
}
