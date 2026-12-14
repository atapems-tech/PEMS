using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>The read-only impact checks of the definition store (SCRUM-450, 457, 459); see <see cref="IDefinitionImpact"/>.</summary>
public sealed class DefinitionImpactService(PEMSDbContext db, IEnumerable<IDefinitionKind> kinds) : IDefinitionImpact
{
    private readonly IReadOnlyDictionary<string, IDefinitionKind> _kinds = kinds.ToDictionary(k => k.Key, StringComparer.Ordinal);

    public async Task<IReadOnlyList<DefinitionUsage>> UsedByAsync(string kind, string key, CancellationToken ct = default)
    {
        // a reference of a page to a component definition is stored as "component-definition"; the store kind is "component"
        var refKind = kind == "component" ? "component-definition" : kind;
        var rows = await db.DefinitionReferences.AsNoTracking()
            .Where(r => (r.ToKind == kind || r.ToKind == refKind) && r.ToKey == key && r.FromVersion!.Definition!.PublishedVersionId == r.FromVersionId)
            .Select(r => new { r.FromVersion!.Definition!.Kind, r.FromVersion.Definition.Key, r.Role })
            .ToListAsync(ct);
        return rows.Select(x => new DefinitionUsage(x.Kind, x.Key, x.Role)).Distinct().OrderBy(u => u.Kind, StringComparer.Ordinal).ThenBy(u => u.Key, StringComparer.Ordinal).ToList();
    }

    public async Task<IReadOnlyList<DefinitionTarget>> ReferencesAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, ct);
        var current = def?.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId);
        if (def == null || current == null || !_kinds.TryGetValue(def.Kind, out var kind)) return [];
        var targets = new List<DefinitionTarget>();
        foreach (var r in kind.References(current.PayloadJson).Distinct())
        {
            var storeKind = r.ToKind == "component-definition" ? "component" : r.ToKind;
            // the same scope as the check before publish: interface components and code routes are not definitions of the store
            var owned = r.ToKind != "component" && r.Role is not ("menu-link" or "routes-to") && _kinds.ContainsKey(storeKind);
            var exists = !owned || await PublishedAsync(storeKind, r.ToKey, ct);
            targets.Add(new DefinitionTarget(storeKind, r.ToKey, r.Role, exists));
        }
        return targets.OrderBy(t => t.Kind, StringComparer.Ordinal).ThenBy(t => t.Key, StringComparer.Ordinal).ToList();
    }

    public async Task<ImpactReport> PrecheckPublishAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, ct);
        if (def == null) return ImpactReport.From([new ImpactItem("blocked", "/", "The definition does not exist.")]);
        var draft = def.Versions.Where(v => v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated).OrderByDescending(v => v.VersionNumber).FirstOrDefault();
        if (draft == null) return ImpactReport.From([new ImpactItem("blocked", "/", "There is no draft to publish.")]);
        return await CheckAsync(def, draft.PayloadJson, ct);
    }

    public async Task<ImpactReport> PrecheckRollbackAsync(int id, int toVersion, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, ct);
        if (def == null) return ImpactReport.From([new ImpactItem("blocked", "/", "The definition does not exist.")]);
        var target = def.Versions.FirstOrDefault(v => v.VersionNumber == toVersion && v.Status is DefinitionStatus.Published or DefinitionStatus.Retired);
        if (target == null) return ImpactReport.From([new ImpactItem("blocked", "/toVersion", "That version does not exist or was never published.")]);
        return await CheckAsync(def, target.PayloadJson, ct);
    }

    private async Task<Definition?> LoadAsync(int id, CancellationToken ct)
        => await db.Definitions.AsNoTracking().Include(d => d.Versions).FirstOrDefaultAsync(d => d.DefinitionId == id, ct);

    /// <summary>A published definition of that kind and key (SCRUM-1241: or a details page its list page holds). SCRUM-1230: a reference-data list may also be an inner list of a published bundle (a record type's choice field names the list's own key).</summary>
    private DefinitionSectionIndex? _sections;

    private async Task<bool> PublishedAsync(string kind, string key, CancellationToken ct)
    {
        if (await db.Definitions.AsNoTracking().AnyAsync(d => d.Kind == kind && d.Key == key && d.PublishedVersionId != null, ct)) return true;
        // SCRUM-1315: an old key a stored container holds is published through its container (its own row is archived)
        _sections ??= await DefinitionStore.BuildSectionsAsync(db, ct);
        if (_sections.All.Any(h => h.Definition.Kind == kind && h.Definition.Key == key)) return true;
        if (RegisteredDefinitions.Has(kind, key)) return true;   // SCRUM-1245: a template or layout the product registers in code
        // SCRUM-1235: a {recordType}-options data source with no row is derived from the published record type
        if (DerivedDataSources.RecordTypeOf(kind, key) is { } recordType)
            return await db.Definitions.AsNoTracking().AnyAsync(d => d.Kind == DerivedDataSources.RecordTypeKind && d.Key == recordType && d.PublishedVersionId != null, ct);
        // SCRUM-1241: a details page may be held by its list page (the details block of page {key} without -details)
        if (kind == "page" && PageDetails.TryListKey(key, out var listKey))
        {
            var list = await db.Definitions.AsNoTracking().Where(d => d.Kind == kind && d.Key == listKey && d.PublishedVersionId != null).Select(d => d.PublishedVersion!.PayloadJson).FirstOrDefaultAsync(ct);
            return list is not null && PageDetails.BlockOf(list) is not null;
        }
        if (kind != "reference-data") return false;
        var bundles = await db.Definitions.AsNoTracking().Where(d => d.Kind == kind && d.PublishedVersionId != null).Select(d => new { d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        return bundles.Any(b => ReferenceDataKind.IsBundle(b.PayloadJson) && ReferenceDataKind.Lists(b.Key, b.PayloadJson).Any(l => l.Key == key));
    }

    private async Task<ImpactReport> CheckAsync(Definition def, string payloadJson, CancellationToken ct)
    {
        var items = new List<ImpactItem>();
        if (_kinds.TryGetValue(def.Kind, out var kind))
        {
            foreach (var r in kind.References(payloadJson).Distinct())
            {
                // interface components come from the registry and menu or route links may point at code routes: only definitions the store owns are checked
                if (r.ToKind == "component" || r.Role is "menu-link" or "routes-to") continue;
                var storeKind = r.ToKind == "component-definition" ? "component" : r.ToKind;
                if (!_kinds.ContainsKey(storeKind)) continue;
                var published = await PublishedAsync(storeKind, r.ToKey, ct);
                if (!published) items.Add(new ImpactItem("blocked", $"/references/{storeKind}/{r.ToKey}", $"The {storeKind} '{r.ToKey}' ({r.Role}) does not exist or is not published."));
            }
        }
        var current = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId);
        if (current != null) items.AddRange(DefinitionCompatibility.Analyze(def.Kind, current.PayloadJson, payloadJson));
        return ImpactReport.From(items);
    }
}
