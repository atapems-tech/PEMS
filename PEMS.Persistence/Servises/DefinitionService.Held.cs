using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using DetailOutcome = PEMS.Application.Definitions.DefinitionOutcome<PEMS.Application.Definitions.DefinitionDetail>;
using VersionOutcome = PEMS.Application.Definitions.DefinitionOutcome<PEMS.Application.Definitions.DefinitionVersionPayload>;

namespace PEMS.Persistence.Services;

/// <summary>The parts a stored definition holds: read, exported and rolled back one by one, and kept to one owner each.</summary>
public sealed partial class DefinitionService
{
    public async Task<HeldDefinition?> HolderAsync(string appKey, string kind, string key, CancellationToken ct = default)
        => (await _store.SectionsAsync(ct)).Find(kind, key, appKey);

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
            return DefinitionOutcome<DefinitionPackage>.Fail(version != null ? DefinitionFailure.NotFound : DefinitionFailure.Conflict,
                version != null ? "not-found" : "not-published");
        var document = Canonical(own.PayloadJson);
        var (title, description) = own.TextsIn(def.TitleJson, def.DescriptionJson);
        var item = new DefinitionPackageItem(own.Kind, own.Key, own.AppKey ?? def.AppKey, title!, description, document, Hash(document), v.VersionNumber);
        return DefinitionOutcome<DefinitionPackage>.Ok(new DefinitionPackage(DefinitionPackage.CurrentFormat, _clock.GetUtcNow().UtcDateTime, new[] { item }));
    }

    /// <inheritdoc />
    public async Task<DetailOutcome> RollbackHeldAsync(HeldDefinition held, int? toVersion, long expectedEnvelopeRevision, string actor,
        CancellationToken ct = default)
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
        if (DefinitionMembers.Changed(def.Kind, def.Key, current.PayloadJson, canonical!).Count == 0)
            return DetailOutcome.Fail(DefinitionFailure.Conflict, "already-published");
        var errors = Check(def.Kind, canonical!).ToList();
        if (errors.Count > 0) return DetailOutcome.Invalid(errors);

        Touch(def, expectedEnvelopeRevision);
        var summary = $"{kind} {key}: " + (toVersion is null ? "reset to the shipped version" : $"rollback to version {toVersion}");
        var next = AddVersion(def, canonical!, summary, _clock.GetUtcNow().UtcDateTime, actor, current.DefinitionVersionId);
        return await PublishAndTellAsync(def, next, actor, ct, envelopeAlreadyTouched: true);
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionUpstream>> GetHeldUpstreamAsync(HeldDefinition held, CancellationToken ct = default)
    {
        if (await HolderRowAsync(held, tracking: false, ct) is not { Origin: DefinitionOrigin.System, PublishedVersion: { } published } def
            || ShippedOf(def) is not { } shipped) return DefinitionOutcome<DefinitionUpstream>.NotFound();
        if (Located(held, published)?.PayloadJson is not { } mine || Located(held, shipped)?.PayloadJson is not { } product)
            return DefinitionOutcome<DefinitionUpstream>.NotFound();

        // the member is customized when it differs from the shipped one; the update changed it when the shipped version its container descends from held
        // another document
        var customized = def.IsCustomized && !JsonNode.DeepEquals(JsonNode.Parse(mine), JsonNode.Parse(product));
        var basedOn = BasedOnShipped(def, published);
        var upstreamChanged = customized && basedOn != null && basedOn != shipped.VersionNumber
            && !(def.Versions.FirstOrDefault(v => v.VersionNumber == basedOn) is { } origin && Located(held, origin)?.PayloadJson is { } was
                && JsonNode.DeepEquals(JsonNode.Parse(was), JsonNode.Parse(product)));
        return Upstream(customized, upstreamChanged, shipped.VersionNumber, basedOn, published.VersionNumber, mine, product);
    }

    /// <summary>The held definition in a version of its container; null when the version does not hold it.</summary>
    private static SectionedDefinition? Located(HeldDefinition held, DefinitionVersion version)
        => ServedDefinitions.Parse(version.PayloadJson) is { } container
            ? DefinitionSections.Locate(held.ContainerKind, held.ContainerKey, container, held.Definition.Kind, held.Definition.Key) : null;

    private static string? Content(HeldDefinition held, DefinitionVersion version) => Located(held, version) is { } own ? Canonical(own.PayloadJson) : null;

    private static DefinitionFieldError HolderHasDraft(Definition container)
    {
        var message = $"The {container.Kind} {container.Key} that holds this definition has an open draft; publish or discard it first.";
        var messageFa = $"{container.Kind} {container.Key} که این تعریف در آن است پیش‌نویس باز دارد؛ نخست آن را منتشر کنید یا کنار بگذارید.";
        return Err("", "draft-exists", "Def_Err_DraftExists", message, messageFa);
    }

    /// <summary>
    /// A definition a container's payload brings in while another container holds it, at its place there: only one of
    /// the two would be served, and which one would depend on their order (<see cref="DefinitionSectionIndex"/>). Not when the draft of
    /// <paramref name="together"/> that holds it takes it out (it moves), and not for one the published version already gives.
    /// </summary>
    private async Task<IReadOnlyList<DefinitionFieldError>> HeldElsewhereAsync(Definition def, string payloadJson, IReadOnlyCollection<int> together,
        CancellationToken ct)
    {
        if (ServedDefinitions.Parse(payloadJson) is not { } container) return [];
        var had = def.PublishedVersion is { } now ? GivenBy(def, now.PayloadJson) : [];
        var added = DefinitionSections.Expand(def.Kind, def.Key, container).Definitions.Where(d => !had.Contains((d.AppKey ?? def.AppKey, d.Kind, d.Key)))
            .ToList();
        if (added.Count == 0) return [];

        var others = together.Where(id => id != def.DefinitionId).Distinct().ToList();
        var given = new Dictionary<(string AppKey, string Kind, string Key), (string Kind, string Key)>();
        var drafted = new HashSet<(string AppKey, string Kind, string Key)>();
        var rows = others.Count == 0 ? [] : (await Rows(tracking: false).Where(d => others.Contains(d.DefinitionId)).ToListAsync(ct))
            .ToDictionary(d => d.DefinitionId);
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
            if (holder is { } h) errors.Add(Told(DefinitionMembers.EntryOf(d, def.Kind), "duplicate-key", "Def_Err_Duplicate", "workbench.heldElsewhere",
                d.Kind, d.Key, h.Kind, h.Key));
        }
        return errors;
    }

    private static HashSet<(string AppKey, string Kind, string Key)> GivenBy(Definition row, string payloadJson)
        => ServedDefinitions.Parse(payloadJson) is { } payload
            ? DefinitionSections.Expand(row.Kind, row.Key, payload).Definitions.Select(d => (d.AppKey ?? row.AppKey, d.Kind, d.Key)).ToHashSet() : [];

    /// <summary>
    /// What nothing reads in a container's payload (<see cref="DefinitionSections.Unread"/>), as errors in both languages: a filled
    /// section no engine reads, an unknown property in a section that is read. A place that holds the same in <paramref name="publishedJson"/> is not
    /// named, so a row already stored is never refused for it (the start only logs it).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> UnreadErrors(string kind, string payloadJson, string? publishedJson = null)
    {
        if (ServedDefinitions.Parse(payloadJson) is not { } payload) return [];
        var published = publishedJson is null ? null : ServedDefinitions.Parse(publishedJson);
        return DefinitionSections.Unread(kind, payload, published).Select(u => u.Section
            ? Told(u.Pointer, "unread-section", "Def_Err_UnreadSection", "workbench.unreadSection", u.Name, kind)
            : Told(u.Pointer, "unknown-property", "Def_Err_UnknownProperty", "workbench.unreadProperty", u.Name, u.Pointer.Split('/')[1], kind)).ToList();
    }

    /// <summary>What a container shows and the program would lose (<see cref="LostParts"/>), as far as the published version did not. In a change set the
    /// action of another container may be new too, so nothing is said of a form that uses it.</summary>
    private async Task<IReadOnlyList<DefinitionFieldError>> LostErrorsAsync(Definition def, string payloadJson, bool inSet, CancellationToken ct)
        => ServedDefinitions.Parse(payloadJson) is not { } payload ? []
            : await LostParts.FindAsync(def.Kind, def.Key, payload, def.PublishedVersion is { } now ? ServedDefinitions.Parse(now.PayloadJson) : null,
                async (kind, key) => inSet && kind == "action" ? null : (await _store.GetPublishedAsync(kind, key, def.AppKey, ct))?.PayloadJson);
}
