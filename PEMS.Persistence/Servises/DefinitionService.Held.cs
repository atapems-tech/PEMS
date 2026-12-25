using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using DetailOutcome = PEMS.Application.Definitions.DefinitionOutcome<PEMS.Application.Definitions.DefinitionDetail>;
using VersionOutcome = PEMS.Application.Definitions.DefinitionOutcome<PEMS.Application.Definitions.DefinitionVersionPayload>;

namespace PEMS.Persistence.Services;

/// <summary>The definitions a stored container (model, flow, screen, module) holds: read and rolled back one by one, put back into the container by an edit under their old key, and kept to one owner each.</summary>
public sealed partial class DefinitionService
{
    // ------------------------------------------------------------------ one definition of a container (SCRUM-767)

    public async Task<HeldDefinition?> HolderAsync(string appKey, string kind, string key, CancellationToken ct = default) => (await _store.SectionsAsync(ct)).Find(kind, key, appKey);

    /// <summary>SCRUM-1315: the container that holds the old row <paramref name="def"/> (never the row itself), or null.</summary>
    private async Task<HeldDefinition?> HeldAsync(Definition def, CancellationToken ct) => await HolderAsync(def.AppKey, def.Kind, def.Key, ct) is { SameRow: false } held ? held : null;

    private Task<Definition?> HolderRowAsync(HeldDefinition held, bool tracking, CancellationToken ct)
        => Rows(tracking).FirstOrDefaultAsync(d => d.AppKey == held.ContainerAppKey && d.Kind == held.ContainerKind && d.Key == held.ContainerKey, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DefinitionVersionPayload>> GetHeldVersionsAsync(HeldDefinition held, CancellationToken ct = default)
    {
        if (await HolderRowAsync(held, tracking: false, ct) is not { } def) return [];
        var served = def.PublishedVersion is { } now ? Content(held, now) : null;
        var found = new List<(DefinitionVersion Version, string Content, bool Open)>();
        string? before = null;
        foreach (var v in def.Versions.OrderBy(v => v.VersionNumber))
        {
            var open = v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated;
            var document = Content(held, v);
            if (document != null && document != (open ? served : before)) found.Add((v, document, open));
            if (!open && v.PublishedAtUtc != null) before = document;   // a shipped version kept beside a customer's was never served
        }
        // the version that brought the document served now is the published one of this definition, whichever later version of the container still carries it
        var current = found.LastOrDefault(f => !f.Open && f.Version.PublishedAtUtc != null && f.Content == served).Version;
        return found.Select(f => new DefinitionVersionPayload(Info(def, f.Version) with
        {
            ContentHash = Hash(f.Content), Status = f.Open ? f.Version.Status : f.Version == current ? DefinitionStatus.Published : DefinitionStatus.Retired,
        }, f.Content)).ToList();
    }

    /// <inheritdoc />
    public async Task<VersionOutcome> GetHeldVersionAsync(HeldDefinition held, int versionNumber, CancellationToken ct = default)
    {
        var def = await HolderRowAsync(held, tracking: false, ct);
        return def?.Versions.FirstOrDefault(v => v.VersionNumber == versionNumber) is { } version && Content(held, version) is { } document
            ? VersionOutcome.Ok(new DefinitionVersionPayload(Info(def, version) with { ContentHash = Hash(document) }, document))
            : VersionOutcome.NotFound();
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionPackage>> ExportHeldAsync(HeldDefinition held, int? version, CancellationToken ct = default)
    {
        if (await HolderRowAsync(held, tracking: false, ct) is not { } def) return DefinitionOutcome<DefinitionPackage>.NotFound();
        var v = version is { } n ? def.Versions.FirstOrDefault(x => x.VersionNumber == n) : def.PublishedVersion;
        if (v == null || Located(held, v) is not { } own)
            return DefinitionOutcome<DefinitionPackage>.Fail(version != null ? DefinitionFailure.NotFound : DefinitionFailure.Conflict, version != null ? "not-found" : "not-published");
        var document = Canonical(own.PayloadJson);
        var item = new DefinitionPackageItem(own.Kind, own.Key, own.AppKey ?? def.AppKey, own.TitleJson ?? def.TitleJson, own.Own ? def.DescriptionJson : own.DescriptionJson, document, Hash(document), v.VersionNumber);
        return DefinitionOutcome<DefinitionPackage>.Ok(new DefinitionPackage(DefinitionPackage.CurrentFormat, DateTime.UtcNow, new[] { item }));
    }

    /// <inheritdoc />
    public async Task<DetailOutcome> RollbackHeldAsync(HeldDefinition held, int? toVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default)
    {
        if (await HolderRowAsync(held, tracking: true, ct) is not { PublishedVersion: { } current } def) return DetailOutcome.NotFound();
        if (def.Revision != expectedEnvelopeRevision) return DetailOutcome.Stale();
        if (OpenDraft(def) != null) return DetailOutcome.Invalid(new[] { HolderHasDraft(def) });
        var target = toVersion is { } n ? def.Versions.FirstOrDefault(v => v.VersionNumber == n)
            : def.Origin == DefinitionOrigin.System ? ShippedOf(def) : null;
        var (kind, key) = (held.Definition.Kind, held.Definition.Key);
        if (target == null || DefinitionMembers.WithMember(def.Kind, def.Key, current.PayloadJson, target.PayloadJson, kind, key) is not { } payload)
            return DetailOutcome.Fail(DefinitionFailure.Conflict, toVersion is null ? "not-shipped" : "version-not-found");
        var canonical = Canonicalize(payload, out var error);
        if (error != null) return DetailOutcome.Invalid(new[] { error });
        if (DefinitionMembers.Changed(def.Kind, def.Key, current.PayloadJson, canonical!).Count == 0) return DetailOutcome.Fail(DefinitionFailure.Conflict, "already-published");
        var errors = Check(def.Kind, canonical!).Concat(await OwnershipErrorsAsync(def, canonical!, ct)).ToList();   // as an old-key publish that goes into the container (FoldAsync)
        if (errors.Count > 0) return DetailOutcome.Invalid(errors);

        Touch(def, expectedEnvelopeRevision);
        var summary = $"{kind} {key}: " + (toVersion is null ? "reset to the shipped version" : $"rollback to version {toVersion}");
        var next = AddVersion(def, canonical!, summary, DateTime.UtcNow, actor, current.DefinitionVersionId);
        return await PublishAndTellAsync(def, next, null, actor, ct, envelopeAlreadyTouched: true);
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionUpstream>> GetHeldUpstreamAsync(HeldDefinition held, CancellationToken ct = default)
    {
        if (await HolderRowAsync(held, tracking: false, ct) is not { Origin: DefinitionOrigin.System, PublishedVersion: { } published } def || ShippedOf(def) is not { } shipped) return DefinitionOutcome<DefinitionUpstream>.NotFound();
        if (Located(held, published)?.PayloadJson is not { } mine || Located(held, shipped)?.PayloadJson is not { } product) return DefinitionOutcome<DefinitionUpstream>.NotFound();

        // the member is customized when it differs from the shipped one; the update changed it when the shipped version its container descends from held another document
        var customized = def.IsCustomized && !JsonNode.DeepEquals(JsonNode.Parse(mine), JsonNode.Parse(product));
        var basedOn = BasedOnShipped(def, published);
        var upstreamChanged = customized && basedOn != null && basedOn != shipped.VersionNumber
            && !(def.Versions.FirstOrDefault(v => v.VersionNumber == basedOn) is { } origin && Located(held, origin)?.PayloadJson is { } was && JsonNode.DeepEquals(JsonNode.Parse(was), JsonNode.Parse(product)));
        return Upstream(customized, upstreamChanged, shipped.VersionNumber, basedOn, published.VersionNumber, mine, product);
    }

    /// <summary>The held definition in a version of its container; null when the version is not sectioned or does not hold it.</summary>
    private static SectionedDefinition? Located(HeldDefinition held, DefinitionVersion version)
        => ContainerOf(held.ContainerKind, version.PayloadJson) is { } container ? DefinitionSections.Locate(held.ContainerKind, held.ContainerKey, container, held.Definition.Kind, held.Definition.Key) : null;

    private static string? Content(HeldDefinition held, DefinitionVersion version) => Located(held, version) is { } own ? Canonical(own.PayloadJson) : null;

    private static DefinitionFieldError HolderHasDraft(Definition container)
        => Err("", "draft-exists", "Def_Err_DraftExists", $"The {container.Kind} {container.Key} that holds this definition has an open draft; publish or discard it first.");

    // ------------------------------------------------------------------ one owner per definition

    /// <summary>SCRUM-515: a customer's edit of a shipped form may not touch its platform fields (see <see cref="FormOwnership"/>); SCRUM-767: nor those of a form a shipped container holds, wherever it is put.</summary>
    /// <param name="product">SCRUM-1273: the product's version the payload brings (<see cref="ProductOf"/>): the platform fields are those of it.</param>
    private async Task<IReadOnlyList<DefinitionFieldError>> OwnershipErrorsAsync(Definition def, string payloadJson, CancellationToken ct, DefinitionVersion? product = null)
    {
        var shipped = (product ?? (def.Origin == DefinitionOrigin.System ? ShippedOf(def) : null))?.PayloadJson;
        if (DefinitionSections.IsContainerKind(def.Kind)) return DefinitionMembers.OwnershipErrors(def.Kind, shipped, payloadJson, await ShippedElsewhereAsync(def, shipped, payloadJson, ct));
        return def.Kind == "form" && shipped != null ? FormOwnership.Protect(shipped, payloadJson) : [];
    }

    /// <summary>
    /// SCRUM-767: the shipped documents, by form key, of the forms <paramref name="payloadJson"/> holds and the product ships in another container or as a row of its own. Asked for a form that comes
    /// in now, or that came in with its platform fields (only the product declares one); a form of the customer's own whose key the product ships later is left alone. A query per such form: a
    /// draft brings in few, most often none.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ShippedElsewhereAsync(Definition def, string? shippedJson, string payloadJson, CancellationToken ct)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var own = shippedJson is null ? new() : DefinitionMembers.FormsIn(def.Kind, shippedJson);
        var published = def.PublishedVersion is { } now ? DefinitionMembers.FormsIn(def.Kind, now.PayloadJson) : new();
        var containers = DefinitionSections.ContainerKinds.ToList();
        foreach (var (key, form) in DefinitionMembers.FormsIn(def.Kind, payloadJson).Where(f => !own.ContainsKey(f.Key)))
        {
            if (published.GetValueOrDefault(key) is { } was && FormOwnership.Protect("{}", was.PayloadJson).Count == 0) continue;
            var appKey = form.AppKey ?? def.AppKey;
            var named = "\"" + key + "\":";   // a stored payload has no white space
            var shipped = await _db.DefinitionVersions.AsNoTracking()
                .Where(v => v.DefinitionId != def.DefinitionId && v.Definition!.Origin == DefinitionOrigin.System && v.Definition.ShippedVersionId == v.DefinitionVersionId
                    && ((v.Definition.Kind == "form" && v.Definition.Key == key && v.Definition.AppKey == appKey) || (containers.Contains(v.Definition.Kind) && v.PayloadJson.Contains(named))))
                .OrderByDescending(v => v.DefinitionVersionId).Select(v => new { v.Definition!.Kind, v.Definition.AppKey, v.PayloadJson }).ToListAsync(ct);   // the one shipped last comes first
            var product = shipped.Select(v => v.Kind == "form" ? v.PayloadJson : DefinitionMembers.FormsIn(v.Kind, v.PayloadJson).GetValueOrDefault(key) is { } held && (held.AppKey ?? v.AppKey) == appKey ? held.PayloadJson : null)
                .FirstOrDefault(p => p != null);
            if (product != null) found[key] = product;
        }
        return found;
    }

    /// <summary>
    /// SCRUM-767 (one owner per definition): a definition a container's payload brings in while another container holds it, at its place there: only one of the two would be served, and which one
    /// would depend on their order (<see cref="DefinitionSectionIndex"/>). Not when the draft of <paramref name="together"/> that holds it takes it out (it moves), and not for one the published
    /// version already gives.
    /// </summary>
    private async Task<IReadOnlyList<DefinitionFieldError>> HeldElsewhereAsync(Definition def, string payloadJson, IReadOnlyCollection<int> together, CancellationToken ct)
    {
        if (ContainerOf(def.Kind, payloadJson) is not { } container) return [];
        var had = def.PublishedVersion is { } now ? GivenBy(def, now.PayloadJson) : [];
        var added = DefinitionSections.Expand(def.Kind, def.Key, container).Definitions.Where(d => !had.Contains((d.AppKey ?? def.AppKey, d.Kind, d.Key))).ToList();
        if (added.Count == 0) return [];

        var others = together.Where(id => id != def.DefinitionId).Distinct().ToList();
        var given = new Dictionary<(string AppKey, string Kind, string Key), (string Kind, string Key)>();
        var drafted = new HashSet<(string AppKey, string Kind, string Key)>();
        var rows = others.Count == 0 ? [] : (await Rows(tracking: false).Where(d => others.Contains(d.DefinitionId)).ToListAsync(ct)).ToDictionary(d => d.DefinitionId);
        foreach (var id in others)
        {
            if (rows.GetValueOrDefault(id) is not { } row || OpenDraft(row) is not { } draft) continue;   // published already in this set: the index has it
            drafted.Add((row.AppKey, row.Kind, row.Key));
            foreach (var d in GivenBy(row, draft.PayloadJson)) given.TryAdd(d, (row.Kind, row.Key));
        }
        var index = await _store.SectionsAsync(ct);
        var errors = new List<DefinitionFieldError>();
        foreach (var d in added)
        {
            var appKey = d.AppKey ?? def.AppKey;
            (string Kind, string Key)? holder = given.TryGetValue((appKey, d.Kind, d.Key), out var other) ? other
                : index.Find(d.Kind, d.Key, appKey) is { } held && (held.ContainerAppKey, held.ContainerKind, held.ContainerKey) is var place
                    && place != (def.AppKey, def.Kind, def.Key) && !drafted.Contains(place) ? (held.ContainerKind, held.ContainerKey) : null;
            if (holder is { } h) errors.Add(Told(DefinitionMembers.EntryOf(d, def.Kind), "duplicate-key", "Def_Err_Duplicate", "workbench.heldElsewhere", d.Kind, d.Key, h.Kind, h.Key));
        }
        return errors;
    }

    /// <summary>What a row gives with <paramref name="payloadJson"/>: a container's definitions; a flat payload itself, and what the published container still holds (it goes into the head).</summary>
    private static HashSet<(string AppKey, string Kind, string Key)> GivenBy(Definition row, string payloadJson)
    {
        var ids = new HashSet<(string AppKey, string Kind, string Key)>();
        var container = ContainerOf(row.Kind, payloadJson);
        if (container is null)
        {
            ids.Add((row.AppKey, row.Kind, row.Key));
            container = row.PublishedVersion is { } now ? ContainerOf(row.Kind, now.PayloadJson) : null;
        }
        if (container is not null)
            foreach (var d in DefinitionSections.Expand(row.Kind, row.Key, container).Definitions) ids.Add((d.AppKey ?? row.AppKey, d.Kind, d.Key));
        return ids;
    }

    // ------------------------------------------------------------------ the four kinds stored (SCRUM-1315)

    /// <summary>SCRUM-1315: the sections of a stored container, or null when the payload is not one (an old kind, or a model, screen or module of today's flat shape).</summary>
    private static JsonObject? ContainerOf(string kind, string payloadJson)
    {
        if (!DefinitionSections.IsContainerKind(kind)) return null;
        try { return JsonNode.Parse(payloadJson) is JsonObject payload && DefinitionSections.IsSectioned(kind, payload) ? payload : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>SCRUM-1315: the references of a payload: a container's are those of every definition it gives.</summary>
    private IEnumerable<DefinitionRef> ReferencesOf(string kind, string payloadJson)
    {
        if (ContainerOf(kind, payloadJson) is not { } container) return _kinds[kind].References(payloadJson);
        return DefinitionSections.Expand(kind, "", container).Definitions.Where(h => _kinds.ContainsKey(h.Kind)).SelectMany(h => _kinds[h.Kind].References(h.PayloadJson)).ToList();
    }

    /// <param name="Own">True when the payload is the head of the container, so its title is the title of the container.</param>
    private sealed record Fold(Definition Container, string Canonical, bool Own);

    /// <summary>
    /// Where a payload of the old shape goes when it is published: into the container that holds its row (<see cref="FoldAsync"/>), or into the head of the row's own container
    /// (<see cref="IntoContainer"/>: the new payload of the row). Both null: it is published as it is.
    /// </summary>
    private async Task<(Fold? Fold, string? Sectioned, DefinitionFieldError? Problem)> PlaceAsync(Definition def, DefinitionVersion version, CancellationToken ct)
    {
        var (fold, foldProblem) = await FoldAsync(def, version, ct);
        if (foldProblem != null) return (null, null, foldProblem);
        var (sectioned, headProblem) = IntoContainer(def, version.PayloadJson);
        return (fold, sectioned, headProblem);
    }

    /// <summary>
    /// SCRUM-1315 (the old-key edit path): a publish of an old (kind, key) that a stored container holds is routed into that container: the published payload is put back in its place
    /// (<see cref="PutBack"/>) and the container gets a new published version in the same save, so the engines, which read the container, serve the edit. Null when no
    /// container holds the row; a problem when the container has an open draft or the payload cannot be put back.
    /// </summary>
    private async Task<(Fold? Fold, DefinitionFieldError? Problem)> FoldAsync(Definition def, DefinitionVersion version, CancellationToken ct)
    {
        if (await HeldAsync(def, ct) is not { } held || await HolderRowAsync(held, tracking: true, ct) is not { PublishedVersion: { } current } container) return (null, null);
        if (OpenDraft(container) != null) return (null, HolderHasDraft(container));
        if (JsonNode.Parse(current.PayloadJson) is not JsonObject payload || DefinitionSections.Locate(container.Kind, container.Key, payload, def.Kind, def.Key) is not { } place) return (null, null);
        if (version.TitleJson is { } title) DefinitionMembers.Retitle(payload, place, title, version.DescriptionJson);
        var (canonical, problem) = PutBack(container.Kind, payload, place, version.PayloadJson);
        // SCRUM-767: the platform fields too: an old-key row that was imported is a customer's row, so its own check does not know the shipped form
        if (ProductOf(def, version) is null) problem ??= (await OwnershipErrorsAsync(container, canonical!, ct)).FirstOrDefault();
        return problem != null ? (null, problem) : (new Fold(container, canonical!, place.Own), null);
    }

    /// <summary>Publishes the container with the definition put back (<see cref="FoldAsync"/>); false when it was changed meanwhile.</summary>
    private async Task<bool> ApplyFoldAsync(Fold fold, Definition from, DefinitionVersion published, string actor, CancellationToken ct)
    {
        var container = fold.Container;
        var next = AddVersion(container, fold.Canonical, $"{from.Kind} {from.Key}: version {published.VersionNumber}", DateTime.UtcNow, actor, container.PublishedVersionId);
        if (fold.Own) (next.TitleJson, next.DescriptionJson) = (published.TitleJson, published.DescriptionJson);
        // SCRUM-1273: the product's definition in a container as the product ships it gives the container as the product ships it now; one the customer changed stays the customer's
        next.IsShipped = published.IsShipped && container is { Origin: DefinitionOrigin.System, IsCustomized: false };
        if (next.IsShipped && !await SaveApartAsync(next, ct)) return false;
        MarkValidated(next, actor);
        await ReplaceReferencesAsync(next, container.Kind, ct);
        await PublishVersionAsync(container, next, actor, ct);
        return true;
    }

    /// <summary>
    /// SCRUM-1316: a same-key row (a model, screen or module that is its own container) gets a payload of the old flat shape (a rollback to a version of before the move, a flat draft):
    /// the flat document goes into the head of the row's container (its published version, else its shipped one; <see cref="PutBack"/>), so the container's members
    /// stay served from it and never fall back to their archived old rows. (null, null) when the row is not such a row or the payload is already sectioned; a container without such a head is
    /// refused before (<see cref="FlatOverContainer"/>).
    /// </summary>
    private (string? Canonical, DefinitionFieldError? Problem) IntoContainer(Definition def, string payloadJson)
    {
        if (!DefinitionSections.IsContainerKind(def.Kind) || DefinitionSections.IsStoredContainer(def.Kind, payloadJson)) return (null, null);
        var basis = new[] { def.PublishedVersion, ShippedOf(def) }.FirstOrDefault(v => v != null && DefinitionSections.IsStoredContainer(def.Kind, v.PayloadJson));
        if (basis is null || JsonNode.Parse(basis.PayloadJson) is not JsonObject container || OwnHead(def, container) is not { } head) return (null, null);
        return PutBack(def.Kind, container, head, payloadJson);
    }

    /// <summary>The head of a container when it is the row's own document (same kind and key).</summary>
    private static SectionedDefinition? OwnHead(Definition def, JsonObject container)
        => DefinitionSections.Head(def.Kind, def.Key, container) is { } head && head.Kind == def.Kind && head.Key == def.Key ? head : null;

    /// <summary>The container with the flat <paramref name="payloadJson"/> at <paramref name="place"/> (<see cref="DefinitionSections.Replace"/>), or the first problem of that.</summary>
    private (string? Canonical, DefinitionFieldError? Problem) PutBack(string kind, JsonObject container, SectionedDefinition place, string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject flat) return (null, NotAnObject());
        if (DefinitionSections.Replace(kind, container, place, flat) is { } problem) return (null, Err("", "container", "Def_Err_Type", problem));
        var canonical = Canonicalize(container.ToJsonString(), out var error);
        error ??= Check(kind, canonical!).FirstOrDefault();
        return error != null ? (null, error) : (canonical, null);
    }

    /// <summary>
    /// SCRUM-767: the refusal of a flat payload for a container that is not its own head (a module without settings, a screen headed by a page, a model headed by a record type): it has no place there,
    /// and published as it is it would take out every definition the container holds. Against the published version, else the shipped one; null for a row that is published flat or has neither.
    /// </summary>
    private static DefinitionFieldError? FlatOverContainer(Definition def, string payloadJson)
    {
        if (!DefinitionSections.IsContainerKind(def.Kind) || DefinitionSections.IsStoredContainer(def.Kind, payloadJson)) return null;
        var basis = def.PublishedVersion ?? ShippedOf(def);
        if (basis is null || ContainerOf(def.Kind, basis.PayloadJson) is not { } container) return null;
        if (OwnHead(def, container) is not null) return null;   // it goes into the head (IntoContainer)
        return Told("", "flat-over-container", "Def_Err_FlatOverContainer", "workbench.flatOverContainer", def.Kind, def.Key);
    }

    /// <summary>
    /// SCRUM-1250 (N5): what nothing reads in a container's payload (<see cref="DefinitionSections.Unread"/>), as errors in both languages: a filled section no engine reads, an unknown property in a
    /// section that is read. A place that holds the same in <paramref name="publishedJson"/> is not named, so a row already stored is never refused for it (the start only logs it). None for a
    /// payload that is not a sectioned container.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> UnreadErrors(string kind, string payloadJson, string? publishedJson = null)
    {
        if (ContainerOf(kind, payloadJson) is not { } payload) return [];
        var published = publishedJson is null ? null : ContainerOf(kind, publishedJson);
        return DefinitionSections.Unread(kind, payload, published).Select(u => u.Section
            ? Told(u.Pointer, "unread-section", "Def_Err_UnreadSection", "workbench.unreadSection", u.Name, kind)
            : Told(u.Pointer, "unknown-property", "Def_Err_UnknownProperty", "workbench.unreadProperty", u.Name, u.Pointer.Split('/')[1], kind)).ToList();
    }
}
