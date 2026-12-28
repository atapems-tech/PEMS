using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Services;

/// <summary>The read-only impact checks of the definition store (SCRUM-450, 457, 459); see <see cref="IDefinitionImpact"/>.</summary>
/// <remarks>SCRUM-767: <paramref name="derived"/> knows what the engines derive at run time and nothing stores (<see cref="IDerivedDefinitions"/>); without
/// it such a reference counts as missing.</remarks>
public sealed class DefinitionImpactService(PEMSDbContext db, IEnumerable<IDefinitionKind> kinds, IDerivedDefinitions? derived = null) : IDefinitionImpact
{
    private readonly IReadOnlyDictionary<string, IDefinitionKind> _kinds = kinds.ToDictionary(k => k.Key, StringComparer.Ordinal);

    public async Task<IReadOnlyList<DefinitionUsage>> UsedByAsync(string kind, string key, CancellationToken ct = default)
        => (await UsersAsync(kind, key, DraftedDefinitions.None, ct)).Distinct().OrderBy(u => u.Kind, StringComparer.Ordinal)
            .ThenBy(u => u.Key, StringComparer.Ordinal).ToList();

    /// <summary>The published definitions that point at (kind, key), the ones in a row of <paramref name="without"/> left out (a draft of the set is
    /// checked by its own references).</summary>
    private async Task<List<DefinitionUsage>> UsersAsync(string kind, string key, DraftedDefinitions without, CancellationToken ct)
    {
        // a reference of a page to a component definition is stored as "component-definition"; the store kind is "component"
        var refKind = kind == "component" ? "component-definition" : kind;
        var rows = await db.DefinitionReferences.AsNoTracking()
            .Where(r => (r.ToKind == kind || r.ToKind == refKind) && r.ToKey == key && r.FromVersion!.Definition!.PublishedVersionId == r.FromVersionId)
            .Select(r => new { r.FromVersion!.Definition!.Kind, r.FromVersion.Definition.Key, r.FromVersion.Definition.AppKey, r.Role })
            .ToListAsync(ct);
        var usages = new List<DefinitionUsage>();
        foreach (var x in rows.Where(x => !without.IsRow(x.Kind, x.Key, x.AppKey)))
        {
            // SCRUM-1316: a container's references are its members': the users are the old definitions inside it that name the target, by their old kind
            // and key
            var members = DefinitionSections.IsContainerKind(x.Kind)
                ? (await SectionsAsync(ct)).All.Where(h => h.ContainerKind == x.Kind && h.ContainerKey == x.Key && h.ContainerAppKey == x.AppKey).ToList()
                : new List<HeldDefinition>();
            var found = members.SelectMany(h => DefinitionMembers.References(h.Definition.Kind, h.Definition.PayloadJson, _kinds)
                .Where(r => (r.ToKind == kind || r.ToKind == refKind) && r.ToKey == key)
                    .Select(r => new DefinitionUsage(h.Definition.Kind, h.Definition.Key, r.Role))).ToList();
            if (found.Count > 0) usages.AddRange(found);
            else usages.Add(new DefinitionUsage(x.Kind, x.Key, x.Role));
        }
        return usages;
    }

    public async Task<IReadOnlyList<DefinitionTarget>> ReferencesAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, ct);
        if (def == null || await CurrentAsync(def, ct) is not { } current) return [];
        var targets = new List<DefinitionTarget>();
        foreach (var r in DefinitionMembers.References(def.Kind, current, _kinds))   // SCRUM-1316: a container's are its members'
        {
            var storeKind = r.ToKind == "component-definition" ? "component" : r.ToKind;
            // the same scope as the check before publish: interface components and code routes are not definitions of the store
            var owned = r.ToKind != "component" && r.Role is not ("menu-link" or "routes-to") && _kinds.ContainsKey(storeKind);
            var exists = !owned || await PublishedAsync(storeKind, r.ToKey, DraftedDefinitions.None, ct);
            targets.Add(new DefinitionTarget(storeKind, r.ToKey, r.Role, exists));
        }
        return targets.OrderBy(t => t.Kind, StringComparer.Ordinal).ThenBy(t => t.Key, StringComparer.Ordinal).ToList();
    }

    public async Task<ImpactReport> PrecheckPublishAsync(int id, CancellationToken ct = default)
        => await PrecheckPublishAsync(id, await DraftsOfAsync([id], ct), ct);

    public async Task<ImpactReport> PrecheckPublishAsync(int id, DraftedDefinitions drafts, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, ct);
        if (def == null) return ImpactReport.From([new ImpactItem("blocked", "/", "The definition does not exist.", "تعریف وجود ندارد.")]);
        if (OpenDraft(def) is not { } draft)
            return ImpactReport.From([new ImpactItem("blocked", "/", "There is no draft to publish.", "پیش‌نویسی برای انتشار نیست.")]);
        return await CheckAsync(def, draft.PayloadJson, drafts, ct);
    }

    public async Task<DraftedDefinitions> DraftsOfAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        var rows = new List<DraftedRow>();
        var asked = ids.Distinct().ToList();
        var found = await db.Definitions.AsNoTracking().Include(d => d.Versions).Where(d => asked.Contains(d.DefinitionId)).ToListAsync(ct);
        foreach (var def in found.OrderBy(d => asked.IndexOf(d.DefinitionId)))
            if (OpenDraft(def) is { } draft) rows.Add(await DraftedAsync(def, draft, ct));
        return new DraftedDefinitions(rows);
    }

    private static DefinitionVersion? OpenDraft(Definition def)
        => def.Versions.Where(v => v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated).OrderByDescending(v => v.VersionNumber).FirstOrDefault();

    /// <summary>The row with <paramref name="version"/> as the payload to publish, against what it is served with now.</summary>
    private async Task<DraftedRow> DraftedAsync(Definition def, DefinitionVersion version, CancellationToken ct)
        => new(def.Kind, def.Key, def.AppKey, version.VersionNumber, def.TitleJson, await CurrentAsync(def, ct), version.PayloadJson, version.ContentHash);

    public async Task<ImpactReport> PrecheckRollbackAsync(int id, int toVersion, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, ct);
        if (def == null) return ImpactReport.From([new ImpactItem("blocked", "/", "The definition does not exist.", "تعریف وجود ندارد.")]);
        var target = def.Versions.FirstOrDefault(v => v.VersionNumber == toVersion && v.Status is DefinitionStatus.Published or DefinitionStatus.Retired);
        if (target == null) return ImpactReport.From([new ImpactItem("blocked", "/toVersion",
            "That version does not exist or was never published.", "این نسخه وجود ندارد یا هرگز منتشر نشده است.")]);
        return await CheckAsync(def, target.PayloadJson, new DraftedDefinitions([await DraftedAsync(def, target, ct)]), ct, rollback: true);
    }

    public async Task<ImpactReport> PrecheckHeldRollbackAsync(HeldDefinition held, int toVersion, CancellationToken ct = default)
    {
        var def = await db.Definitions.AsNoTracking().Include(d => d.Versions)
            .FirstOrDefaultAsync(d => d.AppKey == held.ContainerAppKey && d.Kind == held.ContainerKind && d.Key == held.ContainerKey, ct);
        var target = def?.Versions.FirstOrDefault(v => v.VersionNumber == toVersion && v.Status is DefinitionStatus.Published or DefinitionStatus.Retired);
        if (def == null || target == null)
            return ImpactReport.From([new ImpactItem("blocked", "/toVersion",
                "That version does not exist or was never published.", "این نسخه وجود ندارد یا هرگز منتشر نشده است.")]);
        var (kind, key) = (held.Definition.Kind, held.Definition.Key);
        if (await CurrentAsync(def, ct) is not { } current || DefinitionMembers.WithMember(def.Kind, def.Key, current, target.PayloadJson,
            kind, key) is not { } payload)
            return ImpactReport.From([Finding("blocked", "/toVersion", "workbench.notInVersion", toVersion, def.Kind, def.Key, kind, key)]);
        var report = await CheckAsync(def, payload,
            new DraftedDefinitions([new DraftedRow(def.Kind, def.Key, def.AppKey, target.VersionNumber, def.TitleJson, current, payload)]), ct, rollback: true);
        // the other definitions of the container do not change, so what one of them misses already is no reason against this one
        var own = DefinitionSections.Locate(def.Kind, def.Key, (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(payload)!, kind, key)!;
        var needed = DefinitionMembers.References(kind, own.PayloadJson, _kinds)
            .Select(r => $"/references/{(r.ToKind == "component-definition" ? "component" : r.ToKind)}/{r.ToKey}").ToHashSet(StringComparer.Ordinal);
        return ImpactReport.From(report.Items.Where(i => !i.Path.StartsWith("/references/", StringComparison.Ordinal) || needed.Contains(i.Path)).ToList());
    }

    private async Task<Definition?> LoadAsync(int id, CancellationToken ct)
        => await db.Definitions.AsNoTracking().Include(d => d.Versions).FirstOrDefaultAsync(d => d.DefinitionId == id, ct);

    /// <summary>
    /// SCRUM-1316: the payload the definition is served with now: its published version, or, for an old row archived into a stored container, what the
    /// container holds for it (null when neither).
    /// </summary>
    private async Task<string?> CurrentAsync(Definition def, CancellationToken ct)
    {
        if (def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId) is { } published) return published.PayloadJson;
        return (await SectionsAsync(ct)).Find(def.Kind, def.Key, def.AppKey) is { SameRow: false } held ? held.Definition.PayloadJson : null;
    }

    private async Task<DefinitionSectionIndex> SectionsAsync(CancellationToken ct) => _sections ??= await DefinitionStore.BuildSectionsAsync(db, ct);

    private HashSet<(string Kind, string Key)>? _held;

    /// <summary>True when a published container holds (kind, key); asked for every reference, so from a set.</summary>
    private async Task<bool> HeldAsync(string kind, string key, CancellationToken ct)
        => (_held ??= (await SectionsAsync(ct)).All.Select(h => (h.Definition.Kind, h.Definition.Key)).ToHashSet()).Contains((kind, key));

    /// <summary>SCRUM-1316: the published payload of (kind, key) as it is served: a row of its own, else the container that holds it. SCRUM-767: what a
    /// draft gives or removed comes first.</summary>
    private async Task<string?> PublishedPayloadAsync(string kind, string key, DraftedDefinitions drafts, CancellationToken ct)
    {
        if (drafts.Find(kind, key) is { } drafted) return drafted.PayloadJson;
        if (drafts.Removes(kind, key)) return null;
        var own = await db.Definitions.AsNoTracking().Where(d => d.Kind == kind && d.Key == key && d.PublishedVersionId != null)
            .Select(d => d.PublishedVersion!.PayloadJson).FirstOrDefaultAsync(ct);
        if (own is not null && !DefinitionSections.IsStoredContainer(kind, own)) return own;
        return (await SectionsAsync(ct)).All.FirstOrDefault(h => h.Definition.Kind == kind && h.Definition.Key == key)?.Definition.PayloadJson;
    }

    private DefinitionSectionIndex? _sections;

    /// <summary>
    /// A published definition of that kind and key (SCRUM-1241: or a details page its list page holds). SCRUM-1230: a reference-data list may also be an
    /// inner list of a published bundle (a record type's choice field names the list's own key). SCRUM-767: with <paramref name="drafts"/> published over
    /// them, and including what the engines derive at run time.
    /// </summary>
    private async Task<bool> PublishedAsync(string kind, string key, DraftedDefinitions drafts, CancellationToken ct)
    {
        if (drafts.Find(kind, key) is not null) return true;
        var removed = drafts.Removes(kind, key);
        // a removed head that is served from the draft's own row (a model, screen or module under its own key) is not there any more; another published row
        // of that key still is
        if (!(removed && drafts.IsRow(kind, key)) && await db.Definitions.AsNoTracking()
            .AnyAsync(d => d.Kind == kind && d.Key == key && d.PublishedVersionId != null, ct)) return true;
        // SCRUM-1315: an old key a stored container holds is published through its container (its own row is archived)
        if (!removed && await HeldAsync(kind, key, ct)) return true;
        if (RegisteredDefinitions.Has(kind, key)) return true;   // SCRUM-1245: a template or layout the product registers in code
        // SCRUM-1235: a {recordType}-options data source with no row is derived from the published record type
        if (DerivedDataSources.RecordTypeOf(kind, key) is { } recordType)
        {
            // SCRUM-1316: or held by its model
            if (await PublishedPayloadAsync(DerivedDataSources.RecordTypeKind, recordType, drafts, ct) is not null) return true;
        }
        // SCRUM-1241: a details page may be held by its list page (the details block of page {key} without -details)
        if (kind == "page" && PageDetails.TryListKey(key, out var listKey))
        {
            var list = await PublishedPayloadAsync(kind, listKey, drafts, ct);   // SCRUM-1316: or held by its container
            if (list is not null && PageDetails.BlockOf(list) is not null) return true;
        }
        if (kind == "reference-data")
        {
            var bundles = drafts.All.Where(d => d.Kind == kind)
                .Concat((await BundlesAsync(ct)).Where(b => drafts.Find(b.Kind, b.Key) is null && !drafts.Removes(b.Kind, b.Key)));
            return bundles.Any(b => ReferenceDataKind.IsBundle(b.PayloadJson) && ReferenceDataKind.Lists(b.Key, b.PayloadJson).Any(l => l.Key == key));
        }
        return derived is not null && await derived.ExistsAsync(kind, key, drafts, ct);   // SCRUM-767: model defaults and conventional actions
    }

    private IReadOnlyList<PublishedDefinition>? _bundles;

    /// <summary>SCRUM-1316: the published reference data, the bundles the containers hold too.</summary>
    private async Task<IReadOnlyList<PublishedDefinition>> BundlesAsync(CancellationToken ct)
        => _bundles ??= await DefinitionStore.PublishedOfKindsAsync(db, await SectionsAsync(ct), ["reference-data"], ct);

    /// <summary>
    /// SCRUM-767: what a container's new payload takes away. Before the containers a publish could not delete a definition, so a removal is never silent:
    /// blocked while a definition outside the drafts still uses it (or uses what is derived from it) and nothing else serves it; blocked for a form (its
    /// stored values would have no place, as for a removed field); else a warning. A definition another draft of the set gives has moved: it is compared
    /// with its new payload. A <paramref name="rollback"/> goes back to a version from before a form was added, so there the form nobody uses is a warning:
    /// a publish that added one can be taken back.
    /// </summary>
    private async Task<IReadOnlyList<ImpactItem>> RemovedAsync(Definition def, string currentJson, string payloadJson, DraftedDefinitions drafts,
        bool rollback, CancellationToken ct)
    {
        var items = new List<ImpactItem>();
        foreach (var gone in DefinitionMembers.Removed(def.Kind, def.Key, currentJson, payloadJson))
        {
            if (drafts.Find(gone.Kind, gone.Key) is { } moved)
            {
                items.AddRange(DefinitionCompatibility.Analyze(gone.Kind, gone.PayloadJson, moved.PayloadJson)
                    .Select(i => i with { Path = gone.Pointer + i.Path }));
                continue;
            }
            var at = DefinitionMembers.EntryOf(gone, def.Kind);
            var users = await LeftWithoutAsync(gone, drafts, ct);
            if (users.Count > 0)
            {
                var named = string.Join(", ", users.Take(5).Select(u => u.Kind + " " + u.Key)) + (users.Count > 5 ? $" (+{users.Count - 5})" : "");
                items.Add(Finding("blocked", at, "impact.memberUsed", gone.Kind, gone.Key, named));
            }
            else if (gone.Kind == "form") items.Add(Finding(rollback ? "warning" : "blocked", at, "impact.formRemoved", gone.Key));
            else items.Add(Finding("warning", at, "impact.memberRemoved", gone.Kind, gone.Key));
        }
        return items;
    }

    /// <summary>The users outside the drafts of a removed definition, and of what was there only because of it (a record type's or model's derived keys, a
    /// list page's details page, the lists of a reference-data bundle).</summary>
    private async Task<IReadOnlyList<DefinitionUsage>> LeftWithoutAsync(SectionedDefinition gone, DraftedDefinitions drafts, CancellationToken ct)
    {
        var lost = new HashSet<(string Kind, string Key)> { (gone.Kind, gone.Key) };
        var (dash, dot) = (gone.Key + "-", gone.Key + ".");
        var holds = gone.Kind == "reference-data";   // also named by what it holds (an inner list), so every reference to the kind is asked
        foreach (var r in await db.DefinitionReferences.AsNoTracking()
                     .Where(r => (r.ToKey.StartsWith(dash) || r.ToKey.StartsWith(dot) || (holds && r.ToKind == gone.Kind))
                         && r.FromVersion!.Definition!.PublishedVersionId == r.FromVersionId)
                     .Select(r => new { r.ToKind, r.ToKey }).Distinct().ToListAsync(ct))
            if (_kinds.ContainsKey(r.ToKind)) lost.Add((r.ToKind, r.ToKey));

        var users = new List<DefinitionUsage>();
        foreach (var (kind, key) in lost)
        {
            // still served without it
            if (await PublishedAsync(kind, key, drafts, ct)) continue;
            // it was missing before: not this draft's doing
            if ((kind, key) != (gone.Kind, gone.Key) && !await PublishedAsync(kind, key, DraftedDefinitions.None, ct)) continue;
            users.AddRange(await UsersAsync(kind, key, drafts, ct));
        }
        return users.Distinct().OrderBy(u => u.Kind, StringComparer.Ordinal).ThenBy(u => u.Key, StringComparer.Ordinal).ToList();
    }

    private static ImpactItem Finding(string severity, string path, string text, params object?[] args)
    {
        var message = DefaultTexts.Format(text, args);
        return new ImpactItem(severity, path, DefaultTexts.In(message, "en"), DefaultTexts.In(message, "fa"));
    }

    private async Task<ImpactReport> CheckAsync(Definition def, string payloadJson, DraftedDefinitions drafts, CancellationToken ct, bool rollback = false)
    {
        var items = new List<ImpactItem>();
        foreach (var r in DefinitionMembers.References(def.Kind, payloadJson, _kinds))   // SCRUM-1316: a container's references are its members'
        {
            // interface components come from the registry and menu or route links may point at code routes: only definitions the store owns are checked
            if (r.ToKind == "component" || r.Role is "menu-link" or "routes-to") continue;
            var storeKind = r.ToKind == "component-definition" ? "component" : r.ToKind;
            if (!_kinds.ContainsKey(storeKind)) continue;
            var published = await PublishedAsync(storeKind, r.ToKey, drafts, ct);
            if (!published) items.Add(new ImpactItem("blocked", $"/references/{storeKind}/{r.ToKey}",
                $"The {storeKind} '{r.ToKey}' ({r.Role}) "
                    + "does not exist or is not published.", $"{storeKind} «{r.ToKey}» ({r.Role}) وجود ندارد یا منتشر نشده است."));
        }
        // SCRUM-1316: against what is served now (an archived old row: what its container holds), a container member by member
        if (await CurrentAsync(def, ct) is { } current)
        {
            items.AddRange(DefinitionMembers.Compatibility(def.Kind, def.Key, current, payloadJson));
            items.AddRange(await RemovedAsync(def, current, payloadJson, drafts, rollback, ct));
        }
        return ImpactReport.From(items);
    }
}
