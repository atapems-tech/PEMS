using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Services;

/// <summary>
/// The write path of the definition store (SCRUM-434, ADR-0010/0011): draft → validated → published → retired, rollback by republishing,
/// optimistic concurrency by revision numbers, kind validation, references, per-kind cache stamps. The REST API is its only caller.
/// </summary>
public sealed class DefinitionService : IDefinitionService, IDefinitionShipper, IDefinitionPreflight
{
    private static readonly Regex KeyPattern = new(@"^[a-z0-9]+([._-][a-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly Regex AppKeyPattern = new(@"^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.Compiled);

    private readonly PEMSDbContext _db;
    private readonly IReadOnlyDictionary<string, IDefinitionKind> _kinds;
    private readonly DefinitionLimits _limits;
    private readonly DefinitionStore _store;
    private readonly IReadOnlyList<IDefinitionPublished> _published;
    private readonly IReadOnlyList<IDefinitionDrafted> _drafted;
    private readonly IReadOnlyList<IDefinitionKeyedCheck> _keyedChecks;
    private readonly IReadOnlyList<IDefinitionsChanged> _changed;

    /// <param name="published">SCRUM-1252: what follows a publish (the schema of a module or a model); none in the tests that do not need it.</param>
    /// <param name="drafted">SCRUM-1257: what follows a saved or discarded draft (the change set of a module, model, screen or workflow); none in the tests that do not need it.</param>
    /// <param name="keyedChecks">SCRUM-1262: the checks that need the key and other definitions (the fields of a screen against its model), run on validate and publish after the kind's own
    /// validation, so the REST API, the migrator, the workbench and the change sets refuse the same drafts; none in the tests that do not need them.</param>
    /// <param name="changed">SCRUM-767: what follows a publish once, with every definition it changed (the module data); none in the tests that do not need it.</param>
    public DefinitionService(PEMSDbContext db, IEnumerable<IDefinitionKind> kinds, DefinitionLimits limits, DefinitionStore store, IEnumerable<IDefinitionPublished>? published = null,
        IEnumerable<IDefinitionDrafted>? drafted = null, IEnumerable<IDefinitionKeyedCheck>? keyedChecks = null, IEnumerable<IDefinitionsChanged>? changed = null)
    {
        _db = db;
        _kinds = kinds.ToDictionary(k => k.Key, StringComparer.Ordinal);
        _limits = limits;
        _store = store;
        _published = published?.ToList() ?? [];
        _drafted = drafted?.ToList() ?? [];
        _keyedChecks = keyedChecks?.ToList() ?? [];
        _changed = changed?.ToList() ?? [];
    }

    // ------------------------------------------------------------------ reads

    public async Task<DefinitionPageResult> ListAsync(DefinitionListQuery q, CancellationToken ct = default)
    {
        IQueryable<Definition> rows = _db.Definitions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Kind)) rows = rows.Where(d => d.Kind == q.Kind);
        if (!string.IsNullOrWhiteSpace(q.AppKey)) rows = rows.Where(d => d.AppKey == q.AppKey);
        if (!string.IsNullOrWhiteSpace(q.Q)) { var t = q.Q.Trim(); rows = rows.Where(d => d.Key.Contains(t) || d.TitleJson.Contains(t)); }
        if (q.Published is { } p) rows = rows.Where(d => (d.PublishedVersionId != null) == p);

        var total = await rows.CountAsync(ct);
        IOrderedQueryable<Definition>? ordered = null;
        foreach (var (field, desc) in q.Sort)
        {
            ordered = (field.ToLowerInvariant(), ordered == null, desc) switch
            {
                ("key", true, false) => rows.OrderBy(d => d.Key),
                ("key", true, true) => rows.OrderByDescending(d => d.Key),
                ("key", false, false) => ordered!.ThenBy(d => d.Key),
                ("key", false, true) => ordered!.ThenByDescending(d => d.Key),
                ("kind", true, false) => rows.OrderBy(d => d.Kind),
                ("kind", true, true) => rows.OrderByDescending(d => d.Kind),
                ("kind", false, false) => ordered!.ThenBy(d => d.Kind),
                ("kind", false, true) => ordered!.ThenByDescending(d => d.Kind),
                ("createddate", true, false) => rows.OrderBy(d => d.CreatedAtUtc),
                ("createddate", true, true) => rows.OrderByDescending(d => d.CreatedAtUtc),
                ("createddate", false, false) => ordered!.ThenBy(d => d.CreatedAtUtc),
                ("createddate", false, true) => ordered!.ThenByDescending(d => d.CreatedAtUtc),
                _ => ordered,
            };
        }
        ordered = ordered == null ? rows.OrderBy(d => d.Kind).ThenBy(d => d.Key) : ordered.ThenBy(d => d.DefinitionId);

        var page = await ordered.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .Select(d => new
            {
                d,
                Published = d.PublishedVersion != null ? (int?)d.PublishedVersion.VersionNumber : null,
                HasDraft = d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated),
            }).ToListAsync(ct);
        return new DefinitionPageResult(page.Select(x => Summary(x.d, x.Published, x.HasDraft)).ToList(), total);
    }

    public async Task<DefinitionOutcome<DefinitionDetail>> GetAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        return def == null ? DefinitionOutcome<DefinitionDetail>.NotFound() : DefinitionOutcome<DefinitionDetail>.Ok(Detail(def));
    }

    public async Task<DefinitionOutcome<DefinitionVersionPayload>> GetVersionAsync(int id, int versionNumber, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        var v = def?.Versions.FirstOrDefault(x => x.VersionNumber == versionNumber);
        return v == null ? DefinitionOutcome<DefinitionVersionPayload>.NotFound() : DefinitionOutcome<DefinitionVersionPayload>.Ok(Payload(def!, v));
    }

    public async Task<DefinitionOutcome<DefinitionVersionPayload>> GetDraftAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return DefinitionOutcome<DefinitionVersionPayload>.NotFound();
        var draft = OpenDraft(def);
        return draft == null ? DefinitionOutcome<DefinitionVersionPayload>.Fail(DefinitionFailure.NotFound, "no-draft") : DefinitionOutcome<DefinitionVersionPayload>.Ok(Payload(def, draft));
    }

    // ------------------------------------------------------------------ writes

    public async Task<DefinitionOutcome<DefinitionDetail>> CreateAsync(CreateDefinition c, string actor, CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        var appKey = string.IsNullOrWhiteSpace(c.AppKey) ? "core" : c.AppKey.Trim();
        var kind = (c.Kind ?? "").Trim();
        var key = (c.Key ?? "").Trim();
        if (!Known(kind)) errors.Add(Err("/kind", "unknown-kind", "Def_Err_UnknownKind", $"'{kind}' is not a registered definition kind."));
        if (key.Length is 0 or > 200 || !KeyPattern.IsMatch(key)) errors.Add(Err("/key", "invalid-key", "Def_Err_InvalidKey", "Use lower-case letters, digits and . _ - (for example work-orders.list)."));
        if (appKey.Length > 100 || !AppKeyPattern.IsMatch(appKey)) errors.Add(Err("/appKey", "invalid-app-key", "Def_Err_InvalidAppKey", "Use lower-case letters, digits and -."));
        if (!IsJsonValue(c.TitleJson)) errors.Add(Err("/title", "invalid-json", "Def_Err_InvalidJson", "The title must be a string or a language map."));
        if (c.DescriptionJson != null && !IsJsonValue(c.DescriptionJson)) errors.Add(Err("/description", "invalid-json", "Def_Err_InvalidJson", "The description must be a string or a language map."));
        var canonical = Canonicalize(c.PayloadJson, out var payloadError);
        if (payloadError != null) errors.Add(payloadError with { Pointer = "/payload" });
        if (errors.Count > 0) return DefinitionOutcome<DefinitionDetail>.Invalid(errors);

        if (await _db.Definitions.AnyAsync(d => d.AppKey == appKey && d.Kind == kind && d.Key == key, ct))
            return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "duplicate-key");

        var now = DateTime.UtcNow;
        var def = new Definition { Kind = kind, Key = key, AppKey = appKey, Origin = DefinitionOrigin.Customer, TitleJson = c.TitleJson, DescriptionJson = c.DescriptionJson, CreatedAtUtc = now, CreatedBy = actor };
        var first = NewVersion(1, canonical!, c.ChangeSummary, now, actor, null);
        def.Versions.Add(first);
        _db.Definitions.Add(def);
        if (!await SaveAsync(ct)) return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "duplicate-key");
        await DraftedAsync(def, first, actor, ct);
        return DefinitionOutcome<DefinitionDetail>.Ok(Detail(def));
    }

    public async Task<DefinitionOutcome<DefinitionDetail>> UpdateEnvelopeAsync(int id, string titleJson, string? descriptionJson, long expectedRevision, string actor, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return DefinitionOutcome<DefinitionDetail>.NotFound();
        var errors = new List<DefinitionFieldError>();
        if (!IsJsonValue(titleJson)) errors.Add(Err("/title", "invalid-json", "Def_Err_InvalidJson", "The title must be a string or a language map."));
        if (descriptionJson != null && !IsJsonValue(descriptionJson)) errors.Add(Err("/description", "invalid-json", "Def_Err_InvalidJson", "The description must be a string or a language map."));
        if (errors.Count > 0) return DefinitionOutcome<DefinitionDetail>.Invalid(errors);
        if (def.Revision != expectedRevision) return DefinitionOutcome<DefinitionDetail>.Stale();

        Touch(def, expectedRevision);
        def.TitleJson = titleJson;
        def.DescriptionJson = descriptionJson;
        return await SaveDetailAsync(def, ct);
    }

    public async Task<DefinitionOutcome<DefinitionVersionPayload>> CreateDraftAsync(int id, int? fromVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return DefinitionOutcome<DefinitionVersionPayload>.NotFound();
        if (def.Revision != expectedEnvelopeRevision) return DefinitionOutcome<DefinitionVersionPayload>.Stale();
        if (OpenDraft(def) != null) return DefinitionOutcome<DefinitionVersionPayload>.Fail(DefinitionFailure.Conflict, "draft-exists");
        var source = fromVersion is { } n ? def.Versions.FirstOrDefault(v => v.VersionNumber == n && v.Status is DefinitionStatus.Published or DefinitionStatus.Retired) : def.PublishedVersion;
        // SCRUM-1315: an archived old row that a stored container holds opens its draft from what the container holds now (its publish goes back into the container)
        var held = source == null && fromVersion == null ? await HeldAsync(def, ct) : null;
        if (source == null && held == null) return DefinitionOutcome<DefinitionVersionPayload>.Fail(DefinitionFailure.Conflict, fromVersion != null ? "version-not-found" : "no-published-version");

        Touch(def, expectedEnvelopeRevision);
        var draft = source != null
            ? NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, source.PayloadJson, $"Draft from version {source.VersionNumber}", DateTime.UtcNow, actor, source.DefinitionVersionId)
            : NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, held!.Definition.PayloadJson, $"Draft from the {held.ContainerKind} {held.ContainerKey}", DateTime.UtcNow, actor, null);
        draft.Definition = def;
        _db.DefinitionVersions.Add(draft);
        if (!await SaveAsync(ct)) return DefinitionOutcome<DefinitionVersionPayload>.Stale();
        await DraftedAsync(def, draft, actor, ct);
        return DefinitionOutcome<DefinitionVersionPayload>.Ok(Payload(def, draft));
    }

    public async Task<DefinitionOutcome<DefinitionVersionPayload>> SaveDraftAsync(int id, string payloadJson, string? changeSummary, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionVersionPayload>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return DefinitionOutcome<DefinitionVersionPayload>.Stale();
        var canonical = Canonicalize(payloadJson, out var error);
        if (error != null) return DefinitionOutcome<DefinitionVersionPayload>.Invalid(new[] { error with { Pointer = "/payload" } });

        Touch(draft, expectedDraftRevision);
        draft.PayloadJson = canonical!;
        draft.ContentHash = Hash(canonical!);
        draft.Status = DefinitionStatus.Draft;
        draft.ValidatedAtUtc = null;
        draft.ValidatedBy = null;
        if (changeSummary != null) draft.ChangeSummary = Trim(changeSummary, 500);
        _db.DefinitionReferences.RemoveRange(_db.DefinitionReferences.Where(r => r.FromVersionId == draft.DefinitionVersionId));
        if (!await SaveAsync(ct)) return DefinitionOutcome<DefinitionVersionPayload>.Stale();
        await DraftedAsync(def!, draft, actor, ct);
        return DefinitionOutcome<DefinitionVersionPayload>.Ok(Payload(def!, draft));
    }

    public async Task<DefinitionOutcome<DefinitionVersionPayload>> ValidateAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionVersionPayload>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return DefinitionOutcome<DefinitionVersionPayload>.Stale();
        var errors = await DraftErrorsAsync(def!, draft.PayloadJson, null, ct);
        if (errors.Count > 0) return DefinitionOutcome<DefinitionVersionPayload>.Invalid(errors);

        Touch(draft, expectedDraftRevision);
        MarkValidated(draft, actor);
        await ReplaceReferencesAsync(draft, def!.Kind, ct);
        if (!await SaveAsync(ct)) return DefinitionOutcome<DefinitionVersionPayload>.Stale();
        return DefinitionOutcome<DefinitionVersionPayload>.Ok(Payload(def, draft));
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionVersionPayload>> CheckDraftAsync(int id, IReadOnlyCollection<int>? together = null, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return DefinitionOutcome<DefinitionVersionPayload>.NotFound();
        if (OpenDraft(def) is not { } draft) return DefinitionOutcome<DefinitionVersionPayload>.Fail(DefinitionFailure.NotFound, "no-draft");
        var errors = (await DraftErrorsAsync(def, draft.PayloadJson, together, ct)).ToList();
        if (errors.Count == 0 && (await FoldAsync(def, draft.PayloadJson, ct)).Problem is { } fold) errors.Add(fold);
        if (errors.Count == 0 && IntoContainer(def, draft.PayloadJson).Problem is { } head) errors.Add(head);
        return errors.Count > 0 ? DefinitionOutcome<DefinitionVersionPayload>.Invalid(errors) : DefinitionOutcome<DefinitionVersionPayload>.Ok(Payload(def, draft));
    }

    /// <summary>SCRUM-767: what validate, publish and the check of a change set refuse a draft for: the kind's rules (a container's member by member), the platform fields, a definition another container holds, then the keyed checks (SCRUM-1262).</summary>
    private async Task<IReadOnlyList<DefinitionFieldError>> DraftErrorsAsync(Definition def, string payloadJson, IReadOnlyCollection<int>? together, CancellationToken ct)
    {
        var undoing = DefinitionPublishScope.Current is { Undoing: true };   // what comes back was published before
        if (!undoing && FlatOverContainer(def, payloadJson) is { } flat) return [flat];
        var errors = Check(def.Kind, payloadJson).Concat(await OwnershipErrorsAsync(def, payloadJson, ct)).ToList();
        if (!undoing) errors.AddRange(UnreadErrors(def.Kind, payloadJson, def.PublishedVersion?.PayloadJson));   // SCRUM-1250 (N5): only what this draft brings in
        if (!undoing) errors.AddRange(await HeldElsewhereAsync(def, payloadJson, together ?? [], ct));
        return errors.Count > 0 ? errors : await KeyedErrorsAsync(def, payloadJson, ct);
    }

    public async Task<DefinitionOutcome<DefinitionDetail>> PublishAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionDetail>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return DefinitionOutcome<DefinitionDetail>.Stale();
        var errors = await DraftErrorsAsync(def!, draft.PayloadJson, DefinitionPublishScope.Current?.Drafts, ct);
        if (errors.Count > 0) return DefinitionOutcome<DefinitionDetail>.Invalid(errors);
        var (fold, foldProblem) = await FoldAsync(def!, draft.PayloadJson, ct);   // SCRUM-1315
        if (foldProblem != null) return DefinitionOutcome<DefinitionDetail>.Invalid(new[] { foldProblem });
        var (sectioned, headProblem) = IntoContainer(def, draft.PayloadJson);   // SCRUM-1316
        if (headProblem != null) return DefinitionOutcome<DefinitionDetail>.Invalid(new[] { headProblem });

        Touch(draft, expectedDraftRevision);
        if (sectioned != null)
        {
            draft.PayloadJson = sectioned;
            draft.ContentHash = Hash(sectioned);
        }
        MarkValidated(draft, actor);
        await ReplaceReferencesAsync(draft, def.Kind, ct);
        var before = def.PublishedVersion?.PayloadJson;
        await PublishVersionAsync(def, draft, actor, ct);
        if (fold != null) await ApplyFoldAsync(fold, def, draft, actor, ct);
        return await ChangedAsync(def, before, await SaveDetailAsync(def, ct, evictKind: def.Kind, alsoEvict: fold?.Container.Kind), actor, ct);
    }

    public async Task<DefinitionOutcome<DefinitionDetail>> RollbackAsync(int id, int toVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default, string? changeSummary = null)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return DefinitionOutcome<DefinitionDetail>.NotFound();
        if (def.Revision != expectedEnvelopeRevision) return DefinitionOutcome<DefinitionDetail>.Stale();
        var target = def.Versions.FirstOrDefault(v => v.VersionNumber == toVersion);
        if (target == null || target.Status is DefinitionStatus.Draft or DefinitionStatus.Validated)
            return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "version-not-found");
        if (target.DefinitionVersionId == def.PublishedVersionId) return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "already-published");
        var errors = Check(def.Kind, target.PayloadJson);
        if (errors.Count > 0) return DefinitionOutcome<DefinitionDetail>.Invalid(errors);
        // SCRUM-767: a version of before the move has no place in a container the product ships without a document of its own; a container of the customer's own goes back to what it was
        if (DefinitionPublishScope.Current is not { Undoing: true } && def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId) is { } product
            && DefinitionSections.IsStoredContainer(def.Kind, product.PayloadJson) && FlatOverContainer(def, target.PayloadJson) is { } flat)
            return DefinitionOutcome<DefinitionDetail>.Invalid(new[] { flat });
        var (fold, foldProblem) = await FoldAsync(def, target.PayloadJson, ct);   // SCRUM-1315
        if (foldProblem != null) return DefinitionOutcome<DefinitionDetail>.Invalid(new[] { foldProblem });
        var (restored, headProblem) = IntoContainer(def, target.PayloadJson);   // SCRUM-1316
        if (headProblem != null) return DefinitionOutcome<DefinitionDetail>.Invalid(new[] { headProblem });

        Touch(def, expectedEnvelopeRevision);
        var now = DateTime.UtcNow;
        var copy = NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, restored ?? target.PayloadJson, changeSummary ?? $"Rollback to version {target.VersionNumber}", now, actor, target.DefinitionVersionId);
        copy.Definition = def;
        copy.PayloadSchemaVersion = target.PayloadSchemaVersion;
        _db.DefinitionVersions.Add(copy);
        MarkValidated(copy, actor);
        await ReplaceReferencesAsync(copy, def.Kind, ct);
        var before = def.PublishedVersion?.PayloadJson;
        await PublishVersionAsync(def, copy, actor, ct, envelopeAlreadyTouched: true);
        if (fold != null) await ApplyFoldAsync(fold, def, copy, actor, ct);
        return await ChangedAsync(def, before, await SaveDetailAsync(def, ct, evictKind: def.Kind, alsoEvict: fold?.Container.Kind), actor, ct);
    }

    /// <summary>
    /// SCRUM-767: tells what follows a publish once which definitions it changed: a container's members and head that differ, or a row of an old kind itself (its repeated publish applies it again, as
    /// before). Not inside a change set: the set tells it for all its drafts after its transaction committed.
    /// </summary>
    private async Task<DefinitionOutcome<DefinitionDetail>> ChangedAsync(Definition def, string? beforeJson, DefinitionOutcome<DefinitionDetail> saved, string actor, CancellationToken ct)
    {
        if (!saved.Success || _changed.Count == 0 || DefinitionPublishScope.Current is not null || def.PublishedVersion is not { } published) return saved;
        static SectionedDefinition Itself(Definition d, string json) => new(d.Kind, d.Key, json, null, null, null, "", d.AppKey);
        var changed = DefinitionSections.IsContainerKind(def.Kind) ? DefinitionMembers.Changed(def.Kind, def.Key, beforeJson, published.PayloadJson)
            : [new ChangedDefinition(def.Kind, def.Key, beforeJson is null ? null : Itself(def, beforeJson), Itself(def, published.PayloadJson))];
        if (changed.Count == 0) return saved;
        foreach (var hook in _changed)
        {
            try { await hook.ChangedAsync(changed, actor, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }   // each hook logs its own problems; the publish stands
        }
        return saved;
    }

    // ------------------------------------------------------------------ one definition of a container (SCRUM-767)

    public async Task<DefinitionSummary?> FindAsync(string appKey, string kind, string key, CancellationToken ct = default)
    {
        var row = await _db.Definitions.AsNoTracking().Where(d => d.AppKey == appKey && d.Kind == kind && d.Key == key).Select(d => new
        {
            d, Published = d.PublishedVersion != null ? (int?)d.PublishedVersion.VersionNumber : null,
            HasDraft = d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated),
        }).FirstOrDefaultAsync(ct);
        return row is null || row.d.Key != key ? null : Summary(row.d, row.Published, row.HasDraft);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DefinitionVersionPayload>> GetHeldVersionsAsync(HeldDefinition held, CancellationToken ct = default)
    {
        if (await HolderRowAsync(held, tracking: false, ct) is not { } def) return [];
        var served = def.PublishedVersion is { } now ? Document(held, now) : null;
        var found = new List<(DefinitionVersion Version, string Document, bool Open)>();
        string? before = null;
        foreach (var v in def.Versions.OrderBy(v => v.VersionNumber))
        {
            var open = v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated;
            var document = Document(held, v);
            if (document != null && document != (open ? served : before)) found.Add((v, document, open));
            if (!open && v.PublishedAtUtc != null) before = document;   // a shipped version kept beside a customer's was never served
        }
        // the version that brought the document served now is the published one of this definition, whichever later version of the container still carries it
        var current = found.LastOrDefault(f => !f.Open && f.Version.PublishedAtUtc != null && f.Document == served).Version;
        return found.Select(f => new DefinitionVersionPayload(Info(def, f.Version) with
        {
            ContentHash = Hash(f.Document), Status = f.Open ? f.Version.Status : f.Version == current ? DefinitionStatus.Published : DefinitionStatus.Retired,
        }, f.Document)).ToList();
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionVersionPayload>> GetHeldVersionAsync(HeldDefinition held, int versionNumber, CancellationToken ct = default)
    {
        var def = await HolderRowAsync(held, tracking: false, ct);
        return def?.Versions.FirstOrDefault(v => v.VersionNumber == versionNumber) is { } version && Document(held, version) is { } document
            ? DefinitionOutcome<DefinitionVersionPayload>.Ok(new DefinitionVersionPayload(Info(def, version) with { ContentHash = Hash(document) }, document))
            : DefinitionOutcome<DefinitionVersionPayload>.NotFound();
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
    public async Task<DefinitionOutcome<DefinitionDetail>> RollbackHeldAsync(HeldDefinition held, int? toVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default)
    {
        if (await HolderRowAsync(held, tracking: true, ct) is not { PublishedVersion: { } current } def) return DefinitionOutcome<DefinitionDetail>.NotFound();
        if (def.Revision != expectedEnvelopeRevision) return DefinitionOutcome<DefinitionDetail>.Stale();
        if (OpenDraft(def) != null) return DefinitionOutcome<DefinitionDetail>.Invalid(new[] { HolderHasDraft(def) });
        var target = toVersion is { } n ? def.Versions.FirstOrDefault(v => v.VersionNumber == n)
            : def.Origin == DefinitionOrigin.System ? def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId) : null;
        var (kind, key) = (held.Definition.Kind, held.Definition.Key);
        if (target == null || DefinitionMembers.WithMember(def.Kind, def.Key, current.PayloadJson, target.PayloadJson, kind, key) is not { } payload)
            return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, toVersion is null ? "not-shipped" : "version-not-found");
        var canonical = Canonicalize(payload, out var error);
        if (error != null) return DefinitionOutcome<DefinitionDetail>.Invalid(new[] { error });
        if (DefinitionMembers.Changed(def.Kind, def.Key, current.PayloadJson, canonical!).Count == 0) return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "already-published");
        var errors = Check(def.Kind, canonical!).Concat(await OwnershipErrorsAsync(def, canonical!, ct)).ToList();   // as an old-key publish that goes into the container (FoldAsync)
        if (errors.Count > 0) return DefinitionOutcome<DefinitionDetail>.Invalid(errors);

        Touch(def, expectedEnvelopeRevision);
        var next = NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, canonical!, $"{kind} {key}: " + (toVersion is null ? "reset to the shipped version" : $"rollback to version {toVersion}"), DateTime.UtcNow, actor, current.DefinitionVersionId);
        next.Definition = def;
        _db.DefinitionVersions.Add(next);
        MarkValidated(next, actor);
        await ReplaceReferencesAsync(next, def.Kind, ct);
        await PublishVersionAsync(def, next, actor, ct, envelopeAlreadyTouched: true);
        return await ChangedAsync(def, current.PayloadJson, await SaveDetailAsync(def, ct, evictKind: def.Kind), actor, ct);
    }

    private async Task<Definition?> HolderRowAsync(HeldDefinition held, bool tracking, CancellationToken ct)
    {
        IQueryable<Definition> rows = _db.Definitions.Include(d => d.Versions).Include(d => d.PublishedVersion);
        if (!tracking) rows = rows.AsNoTracking();
        return await rows.FirstOrDefaultAsync(d => d.AppKey == held.ContainerAppKey && d.Kind == held.ContainerKind && d.Key == held.ContainerKey, ct);
    }

    /// <summary>The held definition in a version of its container; null when the version is not sectioned or does not hold it.</summary>
    private static SectionedDefinition? Located(HeldDefinition held, DefinitionVersion version)
        => ContainerOf(held.ContainerKind, version.PayloadJson) is { } container ? DefinitionSections.Locate(held.ContainerKind, held.ContainerKey, container, held.Definition.Kind, held.Definition.Key) : null;

    private static string? Document(HeldDefinition held, DefinitionVersion version) => Located(held, version) is { } own ? Canonical(own.PayloadJson) : null;

    private static DefinitionFieldError HolderHasDraft(Definition container)
        => Err("", "draft-exists", "Def_Err_DraftExists", $"The {container.Kind} {container.Key} that holds this definition has an open draft; publish or discard it first.");

    public async Task<DefinitionOutcome<DefinitionUpstream>> GetUpstreamAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return DefinitionOutcome<DefinitionUpstream>.NotFound();
        var shipped = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId);
        var published = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId);
        if (def.Origin != DefinitionOrigin.System || shipped == null || published == null) return DefinitionOutcome<DefinitionUpstream>.NotFound();

        // the shipped version the customer's published version descends from: follow ClonedFromVersionId back to a version made by shipping
        var basedOn = BasedOnShipped(def, published);
        var upstreamChanged = def.IsCustomized && basedOn != null && basedOn != shipped.VersionNumber;
        return Upstream(def.IsCustomized, upstreamChanged, shipped.VersionNumber, basedOn, published.VersionNumber, published.PayloadJson, shipped.PayloadJson);
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionUpstream>> GetHeldUpstreamAsync(HeldDefinition held, CancellationToken ct = default)
    {
        var def = await HolderRowAsync(held, tracking: false, ct);
        var shipped = def?.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId);
        var published = def?.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId);
        if (def is not { Origin: DefinitionOrigin.System } || shipped == null || published == null) return DefinitionOutcome<DefinitionUpstream>.NotFound();
        if (Located(held, published)?.PayloadJson is not { } mine || Located(held, shipped)?.PayloadJson is not { } product) return DefinitionOutcome<DefinitionUpstream>.NotFound();

        // the member is customized when it differs from the shipped one; the update changed it when the shipped version its container descends from held another document
        var customized = def.IsCustomized && !JsonNode.DeepEquals(JsonNode.Parse(mine), JsonNode.Parse(product));
        var basedOn = BasedOnShipped(def, published);
        var upstreamChanged = customized && basedOn != null && basedOn != shipped.VersionNumber
            && !(def.Versions.FirstOrDefault(v => v.VersionNumber == basedOn) is { } origin && Located(held, origin)?.PayloadJson is { } was && JsonNode.DeepEquals(JsonNode.Parse(was), JsonNode.Parse(product)));
        return Upstream(customized, upstreamChanged, shipped.VersionNumber, basedOn, published.VersionNumber, mine, product);
    }

    private static DefinitionOutcome<DefinitionUpstream> Upstream(bool customized, bool upstreamChanged, int shippedVersion, int? basedOn, int publishedVersion, string publishedJson, string shippedJson)
    {
        var diff = new List<DefinitionDiffEntry>();
        if (customized) DiffNode("", JsonNode.Parse(publishedJson), JsonNode.Parse(shippedJson), diff, MaxDiffEntries);
        return DefinitionOutcome<DefinitionUpstream>.Ok(new DefinitionUpstream(customized, upstreamChanged, shippedVersion, basedOn, publishedVersion, diff, diff.Count >= MaxDiffEntries));
    }

    public async Task<DefinitionOutcome<DefinitionDetail>> ResetToShippedAsync(int id, long expectedEnvelopeRevision, string actor, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return DefinitionOutcome<DefinitionDetail>.NotFound();
        var shipped = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId);
        if (def.Origin != DefinitionOrigin.System || shipped == null) return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "not-shipped");
        if (def.Revision != expectedEnvelopeRevision) return DefinitionOutcome<DefinitionDetail>.Stale();
        if (shipped.DefinitionVersionId == def.PublishedVersionId || !def.IsCustomized) return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "already-published");   // the published payload already is the shipped one
        return await RollbackAsync(id, shipped.VersionNumber, expectedEnvelopeRevision, actor, ct);
    }

    /// <summary>SCRUM-515: a customer's edit of a shipped form may not touch its platform fields (see <see cref="FormOwnership"/>); SCRUM-767: nor those of a form a shipped container holds, wherever it is put.</summary>
    private async Task<IReadOnlyList<DefinitionFieldError>> OwnershipErrorsAsync(Definition def, string payloadJson, CancellationToken ct)
    {
        var shipped = def.Origin == DefinitionOrigin.System ? def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId)?.PayloadJson : null;
        if (DefinitionSections.IsContainerKind(def.Kind)) return DefinitionMembers.OwnershipErrors(def.Kind, shipped, payloadJson, await ShippedElsewhereAsync(def, shipped, payloadJson, ct));
        return def.Kind == "form" && shipped != null ? FormOwnership.Protect(shipped, payloadJson) : [];
    }

    /// <summary>
    /// SCRUM-767: the shipped documents, by form key, of the forms <paramref name="payloadJson"/> holds and the product ships in another container or as a row of its own. Asked for a form that comes
    /// in now, or that came in with its platform fields (only the product declares one); a form of the customer's own whose key the product ships later is left alone.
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
        foreach (var id in others)
        {
            if (await LoadAsync(id, tracking: false, ct) is not { } row || OpenDraft(row) is not { } draft) continue;   // published already in this set: the index has it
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

    /// <inheritdoc />
    public Task<IReadOnlyList<OwnershipProblem>> CheckOwnershipAsync(IReadOnlyList<ShippedDefinition> items, CancellationToken ct = default) => OwnershipPreflightAsync(items, ct);

    private async Task<IReadOnlyList<OwnershipProblem>> OwnershipPreflightAsync(IReadOnlyList<ShippedDefinition> items, CancellationToken ct)
    {
        var problems = new List<OwnershipProblem>();
        foreach (var item in items.Where(i => i.Kind == "form"))
        {
            var def = await _db.Definitions.Include(d => d.Versions).AsNoTracking().FirstOrDefaultAsync(d => d.AppKey == item.AppKey && d.Kind == item.Kind && d.Key == item.Key, ct);
            if (def is not { Origin: DefinitionOrigin.System, IsCustomized: true }) continue;
            var published = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId);
            if (published == null) continue;
            var canonical = Canonicalize(item.PayloadJson, out var perr);
            if (perr != null) continue;                                  // reported by the normal path
            foreach (var c in FormOwnership.Merge(published.PayloadJson, canonical!).Conflicts)
                problems.Add(new OwnershipProblem(item.Kind, item.AppKey, item.Key, c.Field, c.Code, c.Message));
        }
        problems.AddRange(await HeldFormProblemsAsync(items, ct));
        return problems;
    }

    /// <summary>SCRUM-1317: the same conflicts of the form members of the shipped containers (<see cref="DefinitionMembers.OwnershipConflicts"/>), each under the form's old key as before the containers.</summary>
    private async Task<IReadOnlyList<OwnershipProblem>> HeldFormProblemsAsync(IReadOnlyList<ShippedDefinition> items, CancellationToken ct)
    {
        var problems = new List<OwnershipProblem>();
        var containers = items.Where(i => DefinitionSections.IsContainerKind(i.Kind)).ToList();
        if (containers.Count == 0) return problems;
        // the containers a customer changed are few: their keys first, then only those rows with their versions
        var containerKinds = DefinitionSections.ContainerKinds.ToList();
        var customized = (await _db.Definitions.AsNoTracking().Where(d => d.Origin == DefinitionOrigin.System && d.IsCustomized && containerKinds.Contains(d.Kind))
            .Select(d => new { d.AppKey, d.Kind, d.Key }).ToListAsync(ct)).Select(d => (d.AppKey, d.Kind, d.Key)).ToHashSet();
        foreach (var item in containers.Where(i => customized.Contains((i.AppKey, i.Kind, i.Key))))
        {
            var def = await _db.Definitions.Include(d => d.Versions).AsNoTracking().FirstAsync(d => d.AppKey == item.AppKey && d.Kind == item.Kind && d.Key == item.Key, ct);
            var canonical = Canonicalize(item.PayloadJson, out var perr);
            if (perr != null) continue;                                  // reported by the normal path
            var published = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId);
            var shipped = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId);
            if (published == null || ContainerOf(def.Kind, published.PayloadJson) is not { } mine || ContainerOf(def.Kind, canonical!) is not { } now) continue;
            foreach (var (appKey, form, c) in DefinitionMembers.OwnershipConflicts(def.Kind, shipped == null ? null : ContainerOf(def.Kind, shipped.PayloadJson), mine, now))
                problems.Add(new OwnershipProblem("form", appKey ?? item.AppKey, form, c.Field, c.Code, c.Message));
        }
        return problems;
    }

    /// <summary>Publishes the customer's form again with the new platform fields merged in (application fields stay as they are); false when nothing changed.</summary>
    private async Task<bool> MergePlatformFieldsAsync(Definition def, DefinitionVersion current, string newShippedCanonical, string actor, DateTime now, CancellationToken ct)
    {
        var merge = FormOwnership.Merge(current.PayloadJson, newShippedCanonical);
        if (!merge.Ok || merge.MergedJson is null) return false;
        var canonical = Canonicalize(merge.MergedJson, out var error);
        if (error != null || Check(def.Kind, canonical!).Count > 0 || Hash(canonical!) == current.ContentHash) return false;
        var version = NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, canonical!, "Product update: platform fields merged", now, actor, current.DefinitionVersionId);
        version.Definition = def;
        _db.DefinitionVersions.Add(version);
        await _db.SaveChangesAsync(ct);
        await ReplaceReferencesAsync(version, def.Kind, ct);
        MarkValidated(version, actor);
        await PublishVersionAsync(def, version, actor, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private const int MaxDiffEntries = 200;
    private const string ShippedSummary = "Shipped with the product";

    private static int? BasedOnShipped(Definition def, DefinitionVersion from)
    {
        var seen = new HashSet<int>();
        for (var v = from; v != null && seen.Add(v.DefinitionVersionId); v = v.ClonedFromVersionId is { } id ? def.Versions.FirstOrDefault(x => x.DefinitionVersionId == id) : null)
            if (v.ChangeSummary?.StartsWith(ShippedSummary, StringComparison.Ordinal) == true) return v.VersionNumber;
        return null;
    }

    /// <summary>Leaf-level structural difference between two JSON values: objects by property, arrays by index.</summary>
    internal static void DiffNode(string pointer, JsonNode? published, JsonNode? shipped, List<DefinitionDiffEntry> into, int cap)
    {
        if (into.Count >= cap) return;
        if (published is JsonObject po && shipped is JsonObject so)
        {
            foreach (var key in po.Select(p => p.Key).Union(so.Select(p => p.Key)).OrderBy(k => k, StringComparer.Ordinal))
                DiffNode(pointer + "/" + key.Replace("~", "~0").Replace("/", "~1"), po[key], so[key], into, cap);
            return;
        }
        if (published is JsonArray pa && shipped is JsonArray sa)
        {
            for (var i = 0; i < Math.Max(pa.Count, sa.Count); i++)
                DiffNode(pointer + "/" + i, i < pa.Count ? pa[i] : null, i < sa.Count ? sa[i] : null, into, cap);
            return;
        }
        var a = published?.ToJsonString();
        var b = shipped?.ToJsonString();
        if (a == b) return;
        into.Add(new DefinitionDiffEntry(pointer.Length == 0 ? "/" : pointer, published is null ? "added-upstream" : shipped is null ? "removed-upstream" : "changed", a, b));
    }

    public async Task<DefinitionOutcome<DefinitionDetail>> DiscardDraftAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionDetail>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return DefinitionOutcome<DefinitionDetail>.Stale();
        // A definition must keep at least one version: the only version (never published) cannot be discarded, delete the definition instead (not offered yet).
        if (def!.Versions.Count == 1) return DefinitionOutcome<DefinitionDetail>.Fail(DefinitionFailure.Conflict, "only-version");

        Touch(draft, expectedDraftRevision);
        Touch(def, def.Revision);
        _db.DefinitionVersions.Remove(draft);
        def.Versions.Remove(draft);
        var discarded = await SaveDetailAsync(def, ct);
        if (discarded.Success) await DraftedAsync(def, draft, actor, ct, discarded: true);
        return discarded;
    }

    // ------------------------------------------------------------------ export and import

    public async Task<DefinitionOutcome<DefinitionPackage>> ExportAsync(int id, int? version, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return DefinitionOutcome<DefinitionPackage>.NotFound();
        var v = version is { } n ? def.Versions.FirstOrDefault(x => x.VersionNumber == n) : def.PublishedVersion;
        if (v == null) return DefinitionOutcome<DefinitionPackage>.Fail(version != null ? DefinitionFailure.NotFound : DefinitionFailure.Conflict, version != null ? "not-found" : "not-published");
        var item = new DefinitionPackageItem(def.Kind, def.Key, def.AppKey, def.TitleJson, def.DescriptionJson, v.PayloadJson, v.ContentHash, v.VersionNumber);
        return DefinitionOutcome<DefinitionPackage>.Ok(new DefinitionPackage(DefinitionPackage.CurrentFormat, DateTime.UtcNow, new[] { item }));
    }

    public async Task<DefinitionOutcome<DefinitionImportResult>> ImportAsync(DefinitionPackage package, string actor, CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        if (package.Format != DefinitionPackage.CurrentFormat) errors.Add(Err("/format", "unsupported-format", "Def_Err_Format", $"Expected '{DefinitionPackage.CurrentFormat}'."));
        if (package.Items.Count == 0) errors.Add(Err("/items", "empty", "Def_Err_Empty", "The package has no items."));
        var prepared = new List<(DefinitionPackageItem Item, string Canonical)>();
        for (var i = 0; i < package.Items.Count; i++)
        {
            var item = package.Items[i];
            var at = $"/items/{i}";
            if (!Known(item.Kind)) errors.Add(Err(at + "/kind", "unknown-kind", "Def_Err_UnknownKind", $"'{item.Kind}' is not a registered definition kind."));
            if (item.Key.Length is 0 or > 200 || !KeyPattern.IsMatch(item.Key)) errors.Add(Err(at + "/key", "invalid-key", "Def_Err_InvalidKey", "The key is not valid."));
            if (item.AppKey.Length is 0 or > 100 || !AppKeyPattern.IsMatch(item.AppKey)) errors.Add(Err(at + "/appKey", "invalid-app-key", "Def_Err_InvalidAppKey", "The app key is not valid."));
            if (!IsJsonValue(item.TitleJson)) errors.Add(Err(at + "/title", "invalid-json", "Def_Err_InvalidJson", "The title must be a string or a language map."));
            var canonical = Canonicalize(item.PayloadJson, out var perr);
            if (perr != null) { errors.Add(perr with { Pointer = at + "/payload" }); continue; }
            if (!string.Equals(Hash(canonical!), item.ContentHash, StringComparison.OrdinalIgnoreCase))
                errors.Add(Err(at + "/contentHash", "hash-mismatch", "Def_Err_Hash", "The payload does not match its content hash; the package was changed."));
            if (Known(item.Kind))
                errors.AddRange(Check(item.Kind, canonical!).Select(e => e with { Pointer = at + "/payload" + e.Pointer }));
            if (package.Items.Take(i).Any(o => o.AppKey == item.AppKey && o.Kind == item.Kind && o.Key == item.Key))
                errors.Add(Err(at + "/key", "duplicate-in-package", "Def_Err_Duplicate", "The same definition appears twice in the package."));
            prepared.Add((item, canonical!));
        }
        if (errors.Count > 0) return DefinitionOutcome<DefinitionImportResult>.Invalid(errors);

        var created = 0; var updated = 0; var pending = new List<Definition>(); var now = DateTime.UtcNow;
        foreach (var (item, canonical) in prepared)
        {
            var def = await _db.Definitions.Include(d => d.Versions).FirstOrDefaultAsync(d => d.AppKey == item.AppKey && d.Kind == item.Kind && d.Key == item.Key, ct);
            if (def == null)
            {
                def = new Definition { Kind = item.Kind, Key = item.Key, AppKey = item.AppKey, Origin = DefinitionOrigin.Customer, TitleJson = item.TitleJson, DescriptionJson = item.DescriptionJson, CreatedAtUtc = now, CreatedBy = actor };
                def.Versions.Add(NewVersion(1, canonical, $"Imported (version {item.VersionNumber} of the source)", now, actor, null));
                _db.Definitions.Add(def);
                created++;
            }
            else
            {
                if (OpenDraft(def) != null) return DefinitionOutcome<DefinitionImportResult>.Invalid(new[] { Err($"/items/{prepared.FindIndex(p => p.Item == item)}/key", "draft-exists", "Def_Err_DraftExists", "This definition has an open draft; publish or discard it first.") });
                Touch(def, def.Revision);
                var draft = NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, canonical, $"Imported (version {item.VersionNumber} of the source)", now, actor, null);
                draft.Definition = def;
                _db.DefinitionVersions.Add(draft);
                updated++;
            }
            pending.Add(def);
        }
        if (!await SaveAsync(ct)) return DefinitionOutcome<DefinitionImportResult>.Stale();
        foreach (var def in pending)   // SCRUM-1257: an imported draft of the four kinds joins the importer's open change set, so it goes through the same check and publish
            if (OpenDraft(def) is { } draft) await DraftedAsync(def, draft, actor, ct);
        return DefinitionOutcome<DefinitionImportResult>.Ok(new DefinitionImportResult(created, updated, pending.Select(d => d.DefinitionId).ToList()));
    }

    // ------------------------------------------------------------------ shipping (SCRUM-579)

    /// <summary>
    /// Writes the definitions that ship with the product as System definitions. A new key is created and published (version 1, also the shipped version); a key whose shipped content changed is upgraded to a new
    /// published version unless a customer changed it (then the customer's version stays published and the new shipped version is kept as a retired version they can compare with or roll back to); a key a
    /// customer created themselves is never touched. Running it twice changes nothing.
    /// </summary>
    public async Task<DefinitionShipResult> ShipAsync(IReadOnlyList<ShippedDefinition> items, string actor, CancellationToken ct = default)
    {
        int created = 0, upgraded = 0, unchanged = 0, kept = 0, customerOwned = 0;
        var problems = new List<string>();
        var touchedKinds = new HashSet<string>(StringComparer.Ordinal);
        var merged = 0;
        var keptMembers = new List<string>();   // SCRUM-1316

        // SCRUM-515 preflight: an update that cannot keep the customer's application fields and data stops before it changes anything, with every conflict listed at once
        var conflicts = await OwnershipPreflightAsync(items, ct);
        if (conflicts.Count > 0) return new DefinitionShipResult(0, 0, 0, 0, 0, conflicts.Select(c => c.Line).ToList());

        foreach (var item in items)
        {
            _db.ChangeTracker.Clear();   // each item is read, written and saved on its own: the entities of the earlier items are not needed (thousands of tracked definitions made every later save slower and exhausted memory)
            var at = $"{item.Kind}/{item.AppKey}/{item.Key}";
            if (!Known(item.Kind)) { problems.Add($"{at}: '{item.Kind}' is not a registered definition kind."); continue; }
            if (!KeyPattern.IsMatch(item.Key) || !AppKeyPattern.IsMatch(item.AppKey)) { problems.Add($"{at}: the key is not valid."); continue; }
            if (!IsJsonValue(item.TitleJson)) { problems.Add($"{at}: the title must be a string or a language map."); continue; }
            var canonical = Canonicalize(item.PayloadJson, out var perr);
            if (perr != null) { problems.Add($"{at}: {perr.Message}"); continue; }
            var invalid = Check(item.Kind, canonical!);
            if (invalid.Count > 0) { problems.Add($"{at}: {string.Join(" | ", invalid.Take(20).Select(x => $"{x.Pointer} {x.Message}"))}"); continue; }
            var hash = Hash(canonical!);
            var now = DateTime.UtcNow;

            var def = await _db.Definitions.Include(d => d.Versions).FirstOrDefaultAsync(d => d.AppKey == item.AppKey && d.Kind == item.Kind && d.Key == item.Key, ct);
            if (def == null)
            {
                def = new Definition { Kind = item.Kind, Key = item.Key, AppKey = item.AppKey, Origin = DefinitionOrigin.System, TitleJson = item.TitleJson, DescriptionJson = item.DescriptionJson, CreatedAtUtc = now, CreatedBy = actor };
                var first = NewVersion(1, canonical!, "Shipped with the product", now, actor, null);
                def.Versions.Add(first);
                _db.Definitions.Add(def);
                await _db.SaveChangesAsync(ct);                       // the version needs its id before the definition can point at it
                await ReplaceReferencesAsync(first, item.Kind, ct);
                MarkValidated(first, actor);
                await PublishVersionAsync(def, first, actor, ct, envelopeAlreadyTouched: true);
                def.ShippedVersionId = first.DefinitionVersionId;
                await _db.SaveChangesAsync(ct);
                touchedKinds.Add(item.Kind);
                created++;
                continue;
            }
            if (def.Origin != DefinitionOrigin.System) { customerOwned++; continue; }

            var shipped = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId);
            if (shipped?.ContentHash == hash)
            {
                // SCRUM-1316: a same-key row customized before the move still publishes its flat version beside the shipped container: its flat document goes into the container's head,
                // so the container's members are served from it (and not from their archived old rows)
                if (def.IsCustomized && def.PublishedVersion is { } flat && !DefinitionSections.IsStoredContainer(def.Kind, flat.PayloadJson)
                    && MembersOf(def, null, canonical!) is { Kept.Count: > 0 } repair && await PublishMembersAsync(def, repair, actor, now, ct))
                {
                    keptMembers.AddRange(repair.Kept.Select(m => $"{item.Kind} {item.Key}: {m}"));
                    touchedKinds.Add(item.Kind);
                }
                unchanged++;
                continue;
            }

            // SCRUM-1316: a container is customized per member: the product upgrades every member the customer did not change and keeps the ones they did
            var members = def.IsCustomized ? MembersOf(def, shipped, canonical!) : null;
            var next = NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, canonical!, "Shipped with the product (upgrade)", now, actor, shipped?.DefinitionVersionId);
            next.Definition = def;
            _db.DefinitionVersions.Add(next);
            await _db.SaveChangesAsync(ct);
            await ReplaceReferencesAsync(next, item.Kind, ct);
            MarkValidated(next, actor);
            if (def.IsCustomized && members is not { Kept.Count: 0 })
            {
                next.Status = DefinitionStatus.Retired;                // the customer's published version stays; the new shipped one is kept beside it
                next.RetiredAtUtc = now;
                def.ShippedVersionId = next.DefinitionVersionId;
                Touch(def, def.Revision);
                await _db.SaveChangesAsync(ct);
                if (members is not null && await PublishMembersAsync(def, members, actor, now, ct))
                {
                    keptMembers.AddRange(members.Kept.Select(m => $"{item.Kind} {item.Key}: {m}"));
                    touchedKinds.Add(item.Kind);
                }
                if (item.Kind == "form" && def.PublishedVersion is { } current && await MergePlatformFieldsAsync(def, current, canonical!, actor, now, ct)) { merged++; touchedKinds.Add(item.Kind); }
                kept++;
                continue;
            }
            def.TitleJson = item.TitleJson;
            def.DescriptionJson = item.DescriptionJson;
            await PublishVersionAsync(def, next, actor, ct);
            def.ShippedVersionId = next.DefinitionVersionId;
            def.IsCustomized = false;
            await _db.SaveChangesAsync(ct);
            touchedKinds.Add(item.Kind);
            upgraded++;
        }
        foreach (var kind in touchedKinds) _store.Evict(kind);
        return new DefinitionShipResult(created, upgraded, unchanged, kept, customerOwned, problems, merged, keptMembers);
    }

    /// <summary>
    /// SCRUM-1316: the product upgrade of a customized container row, member by member (<see cref="DefinitionMembers.Upgrade"/>): <paramref name="shippedBefore"/> is the version shipped
    /// before (null: none of the container's shape), <paramref name="shippedNow"/> the new one. Null for a row that is not a container kind or whose versions are not JSON objects.
    /// </summary>
    private static MemberUpgrade? MembersOf(Definition def, DefinitionVersion? shippedBefore, string shippedNow)
    {
        if (!DefinitionSections.IsContainerKind(def.Kind) || def.PublishedVersion is not { } current) return null;
        try
        {
            if (JsonNode.Parse(current.PayloadJson) is not JsonObject published || JsonNode.Parse(shippedNow) is not JsonObject now) return null;
            var before = shippedBefore is null ? null : JsonNode.Parse(shippedBefore.PayloadJson) as JsonObject;
            return DefinitionMembers.Upgrade(def.Kind, def.Key, before, published, now);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>SCRUM-1316: publishes the upgraded container with the customer's members kept; false when it is not valid or nothing changed (the customer's version then stays as it is).</summary>
    private async Task<bool> PublishMembersAsync(Definition def, MemberUpgrade members, string actor, DateTime now, CancellationToken ct)
    {
        if (def.PublishedVersion is not { } current) return false;
        var canonical = Canonicalize(members.PayloadJson, out var error);
        if (error != null || Check(def.Kind, canonical!).Count > 0 || Hash(canonical!) == current.ContentHash) return false;
        var version = NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, canonical!, "Product update: kept as customized: " + string.Join(", ", members.Kept), now, actor, current.DefinitionVersionId);
        version.Definition = def;
        _db.DefinitionVersions.Add(version);
        await _db.SaveChangesAsync(ct);
        await ReplaceReferencesAsync(version, def.Kind, ct);
        MarkValidated(version, actor);
        await PublishVersionAsync(def, version, actor, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Definition?> LoadAsync(int id, bool tracking, CancellationToken ct)
    {
        IQueryable<Definition> q = _db.Definitions.Include(d => d.Versions).Include(d => d.PublishedVersion);
        if (!tracking) q = q.AsNoTracking();
        return await q.FirstOrDefaultAsync(d => d.DefinitionId == id, ct);
    }

    private async Task<(Definition? Def, DefinitionVersion? Draft, DefinitionOutcome<T>? Miss)> LoadDraftAsync<T>(int id, CancellationToken ct)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return (null, null, DefinitionOutcome<T>.NotFound());
        var draft = OpenDraft(def);
        return draft == null ? (def, null, DefinitionOutcome<T>.Fail(DefinitionFailure.NotFound, "no-draft")) : (def, draft, null);
    }

    private static DefinitionVersion? OpenDraft(Definition d) => d.Versions.FirstOrDefault(v => v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated);

    private IReadOnlyList<DefinitionFieldError> Check(string kind, string canonicalPayload)
    {
        if (DefinitionMembers.ContainerErrors(kind, canonicalPayload, _kinds, _limits) is { } errors) return errors;   // SCRUM-1315
        return _kinds.TryGetValue(kind, out var k) ? k.Validate(canonicalPayload, _limits) : new[] { Err("/kind", "unknown-kind", "Def_Err_UnknownKind", $"'{kind}' is not a registered definition kind.") };
    }

    // ------------------------------------------------------------------ the four kinds stored (SCRUM-1315)

    /// <summary>SCRUM-1315: a kind the store accepts: a registered kind, or one of the four container kinds (a flow has no handler of its own; what it holds is checked by its old kind).</summary>
    private bool Known(string kind) => _kinds.ContainsKey(kind) || DefinitionSections.IsContainerKind(kind);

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

    public async Task<HeldDefinition?> HolderAsync(string appKey, string kind, string key, CancellationToken ct = default) => (await _store.SectionsAsync(ct)).Find(kind, key, appKey);

    /// <summary>SCRUM-1315: the container that holds the old row <paramref name="def"/> (never the row itself), or null.</summary>
    private async Task<HeldDefinition?> HeldAsync(Definition def, CancellationToken ct)
        => (await _store.SectionsAsync(ct)).Find(def.Kind, def.Key, def.AppKey) is { SameRow: false } held ? held : null;

    private sealed record Fold(Definition Container, string Canonical);

    /// <summary>
    /// SCRUM-1315 (the old-key edit path): a publish of an old (kind, key) that a stored container holds is routed into that container: the published payload is put back in its place
    /// (<see cref="DefinitionSections.Replace"/>) and the container gets a new published version in the same save, so the engines, which read the container, serve the edit. Null when no
    /// container holds the row; a problem when the container has an open draft or the payload cannot be put back.
    /// </summary>
    private async Task<(Fold? Fold, DefinitionFieldError? Problem)> FoldAsync(Definition def, string payloadJson, CancellationToken ct)
    {
        if (await HeldAsync(def, ct) is not { } held) return (null, null);
        var container = await _db.Definitions.Include(d => d.Versions).Include(d => d.PublishedVersion)
            .FirstOrDefaultAsync(d => d.AppKey == held.ContainerAppKey && d.Kind == held.ContainerKind && d.Key == held.ContainerKey, ct);
        if (container?.PublishedVersion is not { } current) return (null, null);
        if (OpenDraft(container) != null)
            return (null, HolderHasDraft(container));
        if (JsonNode.Parse(current.PayloadJson) is not JsonObject payload || DefinitionSections.Locate(container.Kind, container.Key, payload, def.Kind, def.Key) is not { } place) return (null, null);
        if (JsonNode.Parse(payloadJson) is not JsonObject flat) return (null, Err("", "type", "Def_Err_Type", "The payload must be a JSON object."));
        if (DefinitionSections.Replace(container.Kind, payload, place, flat) is { } problem) return (null, Err("", "container", "Def_Err_Type", problem));
        var canonical = Canonicalize(payload.ToJsonString(), out var error);
        if (error != null) return (null, error);
        // SCRUM-767: the platform fields too: an old-key row that was imported is a customer's row, so its own check does not know the shipped form
        var invalid = Check(container.Kind, canonical!).Concat(await OwnershipErrorsAsync(container, canonical!, ct)).ToList();
        return invalid.Count > 0 ? (null, invalid[0]) : (new Fold(container, canonical!), null);
    }

    private async Task ApplyFoldAsync(Fold fold, Definition from, DefinitionVersion published, string actor, CancellationToken ct)
    {
        var container = fold.Container;
        var next = NewVersion(container.Versions.Max(v => v.VersionNumber) + 1, fold.Canonical, $"{from.Kind} {from.Key}: version {published.VersionNumber}", DateTime.UtcNow, actor, container.PublishedVersionId);
        next.Definition = container;
        _db.DefinitionVersions.Add(next);
        MarkValidated(next, actor);
        await ReplaceReferencesAsync(next, container.Kind, ct);
        await PublishVersionAsync(container, next, actor, ct);
    }

    /// <summary>
    /// SCRUM-1316: a same-key row (a model, screen or module that is its own container) gets a payload of the old flat shape (a rollback to a version of before the move, a flat draft):
    /// the flat document goes into the head of the row's container (its published version, else its shipped one; <see cref="DefinitionSections.Replace"/>), so the container's members
    /// stay served from it and never fall back to their archived old rows. (null, null) when the row is not such a row or the payload is already sectioned; a container without such a head is
    /// refused before (<see cref="FlatOverContainer"/>).
    /// </summary>
    private (string? Canonical, DefinitionFieldError? Problem) IntoContainer(Definition def, string payloadJson)
    {
        if (!DefinitionSections.IsContainerKind(def.Kind) || DefinitionSections.IsStoredContainer(def.Kind, payloadJson)) return (null, null);
        var basis = new[] { def.PublishedVersion, def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId) }
            .FirstOrDefault(v => v != null && DefinitionSections.IsStoredContainer(def.Kind, v.PayloadJson));
        if (basis is null || JsonNode.Parse(basis.PayloadJson) is not JsonObject container) return (null, null);
        if (DefinitionSections.Head(def.Kind, def.Key, container) is not { } head || head.Kind != def.Kind || head.Key != def.Key) return (null, null);
        if (JsonNode.Parse(payloadJson) is not JsonObject flat) return (null, Err("", "type", "Def_Err_Type", "The payload must be a JSON object."));
        if (DefinitionSections.Replace(def.Kind, container, head, flat) is { } problem) return (null, Err("", "container", "Def_Err_Type", problem));
        var canonical = Canonicalize(container.ToJsonString(), out var error);
        if (error != null) return (null, error);
        var invalid = Check(def.Kind, canonical!);
        return invalid.Count > 0 ? (null, invalid[0]) : (canonical, null);
    }

    /// <summary>
    /// SCRUM-767: the refusal of a flat payload for a container that is not its own head (a module without settings, a screen headed by a page, a model headed by a record type): it has no place there,
    /// and published as it is it would take out every definition the container holds. Against the published version, else the shipped one; null for a row that is published flat or has neither.
    /// </summary>
    private static DefinitionFieldError? FlatOverContainer(Definition def, string payloadJson)
    {
        if (!DefinitionSections.IsContainerKind(def.Kind) || DefinitionSections.IsStoredContainer(def.Kind, payloadJson)) return null;
        var basis = def.PublishedVersion ?? def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId);
        if (basis is null || ContainerOf(def.Kind, basis.PayloadJson) is not { } container) return null;
        if (DefinitionSections.Head(def.Kind, def.Key, container) is { } head && head.Kind == def.Kind && head.Key == def.Key) return null;   // it goes into the head (IntoContainer)
        return Told("", "flat-over-container", "Def_Err_FlatOverContainer", "workbench.flatOverContainer", def.Kind, def.Key);
    }

    /// <summary>The old kinds a container may hold (members and heads): their rows are archived once a stored container holds them (SCRUM-1315).</summary>
    public static readonly IReadOnlyList<string> ArchivedKinds =
        ["record-type", "workflow", "page", "form", "data-source", "action", "permission-set", "help-article", "route", "reference-data", "model", "screen", "module",
         MenuSection.Kind];   // SCRUM-1250: a module's menu (a menu row an administrator changed is not held: DefinitionStore.BuildSectionsAsync)

    /// <summary>
    /// SCRUM-1315 (start-up, after the containers shipped): every published old row that a stored container now holds (an old kind, or a model, screen or module of the old shape under a key
    /// another container gives) is archived: its published version becomes Retired and it is no longer served; the row, its history and its grants stay, and nothing is deleted. A container
    /// row is never archived. Idempotent: an archived row has no published version, so a second run finds nothing. A customized or customer row is archived too (its version stays in the
    /// history) and named in <paramref name="archivedCustomized"/>, so the seeder can say so.
    /// </summary>
    public async Task<int> ArchiveHeldAsync(string actor, CancellationToken ct = default, ICollection<string>? archivedCustomized = null)
    {
        var index = await DefinitionStore.BuildSectionsAsync(_db, ct);
        if (index.Count == 0) return 0;
        var kinds = ArchivedKinds.ToList();
        var published = await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey }).ToListAsync(ct);
        var ids = published.Where(d => index.Find(d.Kind, d.Key, d.AppKey) is { SameRow: false } && !index.IsContainer(d.Kind, d.Key, d.AppKey)).Select(d => d.DefinitionId).ToList();
        return await ArchiveRowsAsync(ids, (def, version) =>
        {
            if (DefinitionSections.IsStoredContainer(def.Kind, version.PayloadJson)) return false;
            if (def.IsCustomized || def.Origin == DefinitionOrigin.Customer) archivedCustomized?.Add($"{def.Kind} {def.Key}");
            return true;
        }, ct);
    }

    /// <summary>
    /// SCRUM-1318 follow-up (start-up, after <see cref="ArchiveHeldAsync"/>): a container an earlier version of the product shipped and this one does not (the shared screens of the module core,
    /// whose members the module containers took over) is archived the same way: Retired, no longer published, nothing deleted. Only a row that is the product's and untouched (Origin System, not
    /// customized, published as it was shipped, no open draft) and that serves nothing any more: every definition it holds is served from another published container. So no address, answer or permission changes.
    /// A row that does not pass stays published and is named in <paramref name="kept"/> when the product shipped it. Idempotent.
    /// </summary>
    public async Task<int> ArchiveUnshippedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? kept = null)
    {
        if (package.Count == 0) return 0;   // no package says nothing about what is no longer shipped
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        var index = await DefinitionStore.BuildSectionsAsync(_db, ct);
        var serving = index.All.Select(h => (h.ContainerKind, h.ContainerAppKey, h.ContainerKey)).ToHashSet();
        var kinds = DefinitionSections.ContainerKinds.ToList();
        var rows = await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey, Untouched = !d.IsCustomized && d.PublishedVersionId == d.ShippedVersionId
                && !d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated) }).ToListAsync(ct);
        var ids = new List<int>();
        foreach (var d in rows.Where(d => !shipped.Contains((d.Kind, d.AppKey, d.Key)) && index.IsContainer(d.Kind, d.Key, d.AppKey)))
        {
            if (d.Untouched && !serving.Contains((d.Kind, d.AppKey, d.Key))) ids.Add(d.DefinitionId);
            else kept?.Add($"{d.Kind} {d.Key}");
        }
        // a container that holds no definition is left alone: that nothing is served from it says nothing about it
        return await ArchiveRowsAsync(ids, (def, version) => !def.IsCustomized && def.Origin == DefinitionOrigin.System
            && JsonNode.Parse(version.PayloadJson) is JsonObject payload && DefinitionSections.Expand(def.Kind, def.Key, payload).Definitions.Count > 0, ct);
    }

    /// <summary>SCRUM-1250: the "replaces" rule of the screens of the package (<see cref="DefinitionSections.Replaced"/>); see <see cref="IDefinitionShipper.ArchiveReplacedAsync"/>.</summary>
    public async Task<int> ArchiveReplacedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? archivedCustomized = null)
    {
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        var replaced = new HashSet<(string Kind, string Key)>();
        foreach (var item in package.Where(p => p.Kind == DefinitionSections.Screen))
            if (JsonNode.Parse(item.PayloadJson) is JsonObject payload)
                foreach (var row in DefinitionSections.Replaced(item.Kind, item.Key, payload)) replaced.Add(row);
        if (replaced.Count == 0) return 0;
        var kinds = replaced.Select(r => r.Kind).Distinct().ToList();
        var keys = replaced.Select(r => r.Key).Distinct().ToList();
        var rows = await _db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null && kinds.Contains(d.Kind) && keys.Contains(d.Key))
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey }).ToListAsync(ct);
        var ids = rows.Where(d => replaced.Contains((d.Kind, d.Key)) && !shipped.Contains((d.Kind, d.AppKey, d.Key))).Select(d => d.DefinitionId).ToList();
        return await ArchiveRowsAsync(ids, (def, _) =>
        {
            if (def.IsCustomized || def.Origin == DefinitionOrigin.Customer) archivedCustomized?.Add($"{def.Kind} {def.Key}");
            return true;
        }, ct);
    }

    /// <summary>The archive of SCRUM-1315: the published version of each row <paramref name="may"/> accepts becomes Retired and the row has no published version; the rows, their history and their grants stay.</summary>
    private async Task<int> ArchiveRowsAsync(IReadOnlyList<int> ids, Func<Definition, DefinitionVersion, bool> may, CancellationToken ct)
    {
        var archived = 0;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in ids.Chunk(200))
        {
            var rows = await _db.Definitions.Include(d => d.PublishedVersion).Where(d => batch.Contains(d.DefinitionId)).ToListAsync(ct);
            var now = DateTime.UtcNow;
            foreach (var def in rows)
            {
                if (def.PublishedVersion is not { } version || !may(def, version)) continue;
                version.Status = DefinitionStatus.Retired;          // kept: the row, its history and its grants stay; it is no longer served
                version.RetiredAtUtc = now;
                def.PublishedVersion = null;
                def.PublishedVersionId = null;
                Touch(def, def.Revision);
                touched.Add(def.Kind);
                archived++;
            }
            await _db.SaveChangesAsync(ct);
            _db.ChangeTracker.Clear();
        }
        foreach (var kind in touched)
        {
            var stamp = await _db.DefinitionStamps.FirstOrDefaultAsync(s => s.Kind == kind, ct);
            if (stamp == null) _db.DefinitionStamps.Add(new DefinitionStamp { Kind = kind, Value = 1 });
            else { _db.Entry(stamp).Property(s => s.Value).OriginalValue = stamp.Value; stamp.Value++; }
            await _db.SaveChangesAsync(ct);
            _store.Evict(kind);
        }
        _db.ChangeTracker.Clear();
        return archived;
    }

    /// <summary>SCRUM-1262: the findings of the keyed checks of the definition's kind (<see cref="DefinitionMembers.KeyedErrorsAsync"/>) on <paramref name="payloadJson"/>.</summary>
    private Task<IReadOnlyList<DefinitionFieldError>> KeyedErrorsAsync(Definition def, string payloadJson, CancellationToken ct)
        => DefinitionMembers.KeyedErrorsAsync(def.AppKey, def.Kind, def.Key, payloadJson, _keyedChecks, ct);

    private static void MarkValidated(DefinitionVersion v, string actor)
    {
        v.Status = DefinitionStatus.Validated;
        v.ValidatedAtUtc = DateTime.UtcNow;
        v.ValidatedBy = actor;
    }

    private async Task ReplaceReferencesAsync(DefinitionVersion v, string kind, CancellationToken ct)
    {
        if (v.DefinitionVersionId != 0)
            _db.DefinitionReferences.RemoveRange(await _db.DefinitionReferences.Where(r => r.FromVersionId == v.DefinitionVersionId).ToListAsync(ct));
        foreach (var r in ReferencesOf(kind, v.PayloadJson).Distinct())
            v.References.Add(new DefinitionReference { ToKind = r.ToKind, ToKey = r.ToKey, Role = r.Role });
    }

    private async Task PublishVersionAsync(Definition def, DefinitionVersion next, string actor, CancellationToken ct, bool envelopeAlreadyTouched = false)
    {
        var now = DateTime.UtcNow;
        if (def.PublishedVersion is { } old)
        {
            old.Status = DefinitionStatus.Retired;
            old.RetiredAtUtc = now;
        }
        next.Status = DefinitionStatus.Published;
        next.PublishedAtUtc = now;
        next.PublishedBy = actor;
        def.PublishedVersion = next;
        if (!envelopeAlreadyTouched) Touch(def, def.Revision);
        if (def.Origin == DefinitionOrigin.System && def.ShippedVersionId is { } shipped)
        {
            var shippedHash = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == shipped)?.ContentHash;
            def.IsCustomized = shippedHash != null && shippedHash != next.ContentHash;
        }
        var stamp = await _db.DefinitionStamps.FirstOrDefaultAsync(s => s.Kind == def.Kind, ct);
        if (stamp == null) _db.DefinitionStamps.Add(new DefinitionStamp { Kind = def.Kind, Value = 1 });
        else { _db.Entry(stamp).Property(s => s.Value).OriginalValue = stamp.Value; stamp.Value++; }
    }

    private void Touch(Definition d, long expected)
    {
        _db.Entry(d).Property(x => x.Revision).OriginalValue = expected;
        d.Revision = expected + 1;
    }

    private void Touch(DefinitionVersion v, long expected)
    {
        _db.Entry(v).Property(x => x.Revision).OriginalValue = expected;
        v.Revision = expected + 1;
    }

    private async Task<bool> SaveAsync(CancellationToken ct)
    {
        try { await _db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException) { _db.ChangeTracker.Clear(); return false; }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); return false; }
    }

    private async Task<DefinitionOutcome<DefinitionDetail>> SaveDetailAsync(Definition def, CancellationToken ct, string? evictKind = null, string? alsoEvict = null)
    {
        if (!await SaveAsync(ct)) return DefinitionOutcome<DefinitionDetail>.Stale();
        if (evictKind != null) _store.Evict(evictKind);
        if (alsoEvict != null) _store.Evict(alsoEvict);   // SCRUM-1315: the container an old-key publish went into
        if (evictKind != null && def.PublishedVersion is { } published)   // a publish or a rollback: SCRUM-1252, what follows it (each hook logs its own problems; the publish stands)
        {
            var targets = new List<(string Kind, string Key)> { (def.Kind, def.Key) };
            // SCRUM-1315: a container's head under another kind or key (a flow's workflow, a model's record type) is published with it, so what follows its publish follows too
            if (ContainerOf(def.Kind, published.PayloadJson) is { } container && DefinitionSections.Head(def.Kind, def.Key, container) is { } head && (head.Kind, head.Key) != (def.Kind, def.Key))
                targets.Add((head.Kind, head.Key));
            foreach (var (kind, key) in targets)
                foreach (var hook in _published)
                {
                    try { await hook.PublishedAsync(kind, key, def.AppKey, published.PublishedBy ?? "system", ct); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { DefinitionPublishScope.Current?.Fail($"{kind} {key}: {ex.Message}"); }   // SCRUM-1257: inside a change set the set fails
                }
        }
        return DefinitionOutcome<DefinitionDetail>.Ok(Detail(def));
    }

    /// <summary>SCRUM-1257: what follows a saved or discarded draft (each hook logs its own problems; the draft stands).</summary>
    private async Task DraftedAsync(Definition def, DefinitionVersion draft, string actor, CancellationToken ct, bool discarded = false)
    {
        foreach (var hook in _drafted)
        {
            try { await hook.DraftedAsync(new DefinitionDraft(def.Kind, def.Key, def.AppKey, draft.VersionNumber, draft.PayloadJson, draft.ContentHash, draft.ChangeSummary, actor, discarded), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
    }

    private DefinitionVersion NewVersion(int number, string canonicalPayload, string? summary, DateTime now, string actor, int? clonedFrom) => new()
    {
        VersionNumber = number,
        Status = DefinitionStatus.Draft,
        PayloadJson = canonicalPayload,
        ContentHash = Hash(canonicalPayload),
        ChangeSummary = Trim(summary, 500),
        ClonedFromVersionId = clonedFrom,
        CreatedAtUtc = now,
        CreatedBy = actor,
    };

    private static string? Trim(string? s, int max) => s == null ? null : (s.Length <= max ? s : s[..max]);

    private static DefinitionFieldError Err(string pointer, string code, string key, string message) => new(pointer, code, key, message);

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

    /// <summary>An error with a text of default-texts.json, in both languages.</summary>
    private static DefinitionFieldError Told(string pointer, string code, string key, string text, params object?[] args)
    {
        var message = DefaultTexts.Format(text, args);
        return new(pointer, code, key, DefaultTexts.In(message, "en"), DefaultTexts.In(message, "fa"));
    }

    private static bool IsJsonValue(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { var n = JsonNode.Parse(json); return n is JsonObject or JsonValue; } catch (JsonException) { return false; }
    }

    /// <summary>SCRUM-1270: the old kinds whose definitions of a converted module the models replace (a permission set, a route, a menu or a workflow stays until retired by hand).</summary>
    private static readonly HashSet<string> ConvertedKinds = new(StringComparer.Ordinal) { "record-type", "page", "form", "action", "data-source", "reference-data" };

    public async Task<int> RetireSupersededAsync(IReadOnlyList<ShippedDefinition> package, string actor, CancellationToken ct = default, ICollection<string>? retiredCustomized = null)
    {
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        // SCRUM-1270 (design §4): a module whose models the package ships is converted to the four kinds; its old definitions keyed "m-..." of the kinds the models replace (record types, pages,
        // forms, actions, data sources, reference data) that the package no longer ships are retired like a convention's, since the models, their derived screens and its screens now serve them
        var converted = package.Where(p => p.Kind == SlugKinds.Model && p.Key.IndexOf('.') > 0).Select(p => p.Key[..p.Key.IndexOf('.')])
            .Where(m => m != Slug.AdminModule).Select(m => m + "-").ToHashSet(StringComparer.Ordinal);
        var retired = 0;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in _kinds.Values)
        {
            // a package without this kind says nothing about what of it is no longer shipped; SCRUM-1245: except for the definitions the product now registers in code
            var registers = RegisteredDefinitions.All.Any(e => e.Kind == kind.Key);
            if (!package.Any(p => p.Kind == kind.Key) && !registers) continue;
            var candidates = await _db.Definitions.Include(d => d.PublishedVersion)
                .Where(d => d.Kind == kind.Key && d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null).ToListAsync(ct);
            foreach (var def in candidates)
            {
                if (shipped.Contains((def.Kind, def.AppKey, def.Key)) || def.PublishedVersion is not { } published) continue;
                var registered = def.AppKey == RegisteredDefinitions.AppKey && RegisteredDefinitions.Has(def.Kind, def.Key);   // SCRUM-1245/1246: a System row of a template, layout or menu now in code
                var replacedByModels = ConvertedKinds.Contains(def.Kind) && converted.Any(prefix => def.Key.StartsWith(prefix, StringComparison.Ordinal));   // SCRUM-1270
                // a customized row still wins over a convention; SCRUM-1270 (recovery): not over a converted module, whose old record table the model took over (a published record type would make
                // it again, empty) and whose old addresses redirect to the module's screens (a published page would keep answering there, on retired data sources)
                if (def.IsCustomized && !replacedByModels) continue;
                if (!registered && !replacedByModels && !kind.SupersededByConvention(def.Key, published.PayloadJson)) continue;
                if (def.IsCustomized) retiredCustomized?.Add($"{def.Kind} {def.Key}");
                var now = DateTime.UtcNow;
                published.Status = DefinitionStatus.Retired;          // the rows stay (history, a roll-back); the engine now derives the definition
                published.RetiredAtUtc = now;
                def.PublishedVersion = null;
                def.PublishedVersionId = null;
                Touch(def, def.Revision);
                touched.Add(def.Kind);
                retired++;
            }
            if (touched.Contains(kind.Key))
            {
                var stamp = await _db.DefinitionStamps.FirstOrDefaultAsync(s => s.Kind == kind.Key, ct);
                if (stamp == null) _db.DefinitionStamps.Add(new DefinitionStamp { Kind = kind.Key, Value = 1 });
                else { _db.Entry(stamp).Property(s => s.Value).OriginalValue = stamp.Value; stamp.Value++; }
                await _db.SaveChangesAsync(ct);
            }
            _db.ChangeTracker.Clear();
        }
        foreach (var kind in touched) _store.Evict(kind);
        return retired;
    }

    public async Task<int> UpgradeStoredAsync(CancellationToken ct = default)
    {
        var versions = await _db.DefinitionVersions.Where(v => v.PayloadJson.Contains("\"options\":")).ToListAsync(ct);
        var changed = 0;
        foreach (var version in versions)
        {
            JsonNode? node;
            try { node = JsonNode.Parse(version.PayloadJson); }
            catch (JsonException) { continue; }
            if (PEMS.UI.Abstractions.ComponentSettings.Split(node) == 0) continue;
            version.PayloadJson = Sort(node)!.ToJsonString(CanonicalOptions);
            version.ContentHash = Hash(version.PayloadJson);
            version.PayloadSchemaVersion = Math.Max(version.PayloadSchemaVersion, 2);   // 2: rendered components hold settings and inputs
            changed++;
        }
        if (changed > 0) await _db.SaveChangesAsync(ct);
        return changed + await RetireMergedFormKeysAsync(ct) + await RetireHeldDetailsPagesAsync(ct);
    }

    /// <summary>
    /// SCRUM-1241: a shipped list page now holds its details page as a block (<see cref="PageDetails"/>). The old System page {key}-details that nobody customized stops
    /// being published (the versions are kept), so /p/{key}-details is served from the block; a customized or customer page keeps its key and wins.
    /// </summary>
    private async Task<int> RetireHeldDetailsPagesAsync(CancellationToken ct)
    {
        var withBlock = await _db.Definitions.AsNoTracking()
            .Where(d => d.Kind == "page" && d.PublishedVersion != null && d.PublishedVersion.PayloadJson.Contains("\"" + PageDetails.Property + "\":"))
            .Select(d => new { d.AppKey, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        var held = withBlock.Where(p => PageDetails.BlockOf(p.PayloadJson) is not null).Select(p => (p.AppKey, Key: p.Key + PageDetails.Suffix)).ToHashSet();
        if (held.Count == 0) return 0;
        var names = held.Select(k => k.Key).ToList();
        var candidates = await _db.Definitions.Include(d => d.PublishedVersion)
            .Where(d => d.Kind == "page" && d.Origin == DefinitionOrigin.System && !d.IsCustomized && d.PublishedVersionId != null && names.Contains(d.Key)).ToListAsync(ct);
        var retired = 0;
        var now = DateTime.UtcNow;
        foreach (var def in candidates.Where(d => held.Contains((d.AppKey, d.Key))))
        {
            def.PublishedVersion!.Status = DefinitionStatus.Retired;
            def.PublishedVersion.RetiredAtUtc = now;
            def.PublishedVersion = null;
            def.PublishedVersionId = null;
            Touch(def, def.Revision);
            retired++;
        }
        if (retired == 0) return 0;
        var stamp = await _db.DefinitionStamps.FirstOrDefaultAsync(s => s.Kind == "page", ct);   // the other instances read the page store again
        if (stamp == null) _db.DefinitionStamps.Add(new DefinitionStamp { Kind = "page", Value = 1 });
        else { _db.Entry(stamp).Property(s => s.Value).OriginalValue = stamp.Value; stamp.Value++; }
        await _db.SaveChangesAsync(ct);
        _store.Evict("page");
        return retired;
    }

    /// <summary>
    /// SCRUM-1225: the shipped {base}-create and {base}-edit forms became one form {base} with modes. Their old System definitions that nobody customized stop being
    /// published (the versions are kept), so the old keys open the merged form through the pipeline; a customized or customer definition keeps its key and wins.
    /// </summary>
    private async Task<int> RetireMergedFormKeysAsync(CancellationToken ct)
    {
        var withModes = await _db.Definitions.AsNoTracking()
            .Where(d => d.Kind == "form" && d.Origin == DefinitionOrigin.System && d.PublishedVersion != null && d.PublishedVersion.PayloadJson.Contains("\"" + FormModes.Property + "\":"))
            .Select(d => new { d.AppKey, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        var merged = withModes.Where(m => { try { return FormModes.HasModes(JsonNode.Parse(m.PayloadJson)); } catch (JsonException) { return false; } }).ToList();
        if (merged.Count == 0) return 0;
        var oldKeys = merged.SelectMany(m => new[] { (m.AppKey, Key: m.Key + "-" + FormModes.Create), (m.AppKey, Key: m.Key + "-" + FormModes.Edit) }).ToHashSet();
        var names = oldKeys.Select(k => k.Key).ToList();
        var candidates = await _db.Definitions.Include(d => d.PublishedVersion)
            .Where(d => d.Kind == "form" && d.Origin == DefinitionOrigin.System && !d.IsCustomized && d.PublishedVersionId != null && names.Contains(d.Key)).ToListAsync(ct);
        var retired = 0;
        var now = DateTime.UtcNow;
        foreach (var def in candidates.Where(d => oldKeys.Contains((d.AppKey, d.Key))))
        {
            def.PublishedVersion!.Status = DefinitionStatus.Retired;
            def.PublishedVersion.RetiredAtUtc = now;
            def.PublishedVersion = null;
            def.PublishedVersionId = null;
            Touch(def, def.Revision);
            retired++;
        }
        if (retired == 0) return 0;
        var stamp = await _db.DefinitionStamps.FirstOrDefaultAsync(s => s.Kind == "form", ct);   // the other instances read the form store again
        if (stamp == null) _db.DefinitionStamps.Add(new DefinitionStamp { Kind = "form", Value = 1 });
        else { _db.Entry(stamp).Property(s => s.Value).OriginalValue = stamp.Value; stamp.Value++; }
        await _db.SaveChangesAsync(ct);
        _store.Evict("form");
        return retired;
    }

    public static string Hash(string canonical) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

    /// <summary>Compact JSON with sorted property names; limits on size, depth and shape (must be an object).</summary>
    private string? Canonicalize(string? json, out DefinitionFieldError? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = Err("", "required", "Def_Err_Required", "The payload is required."); return null; }
        if (Encoding.UTF8.GetByteCount(json) > _limits.MaxPayloadBytes) { error = Err("", "too-large", "Def_Err_TooLarge", $"The payload is larger than {_limits.MaxPayloadBytes} bytes."); return null; }
        JsonNode? node;
        try { node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = _limits.MaxJsonDepth }); }
        catch (JsonException ex) { error = Err("", "malformed", "Def_Err_Malformed", ex.Message); return null; }
        if (node is not JsonObject) { error = Err("", "type", "Def_Err_Type", "The payload must be a JSON object."); return null; }
        return Sort(node)!.ToJsonString(CanonicalOptions);
    }

    /// <summary>The canonical text of a stored payload (its limits were checked when it was stored).</summary>
    private static string Canonical(string payloadJson) => Sort(JsonNode.Parse(payloadJson))!.ToJsonString(CanonicalOptions);

    private static readonly JsonSerializerOptions CanonicalOptions = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonNode? Sort(JsonNode? n) => n switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
        JsonArray a => new JsonArray(a.Select(x => Sort(x)).ToArray()),
        null => null,
        _ => n.DeepClone(),
    };

    private static DefinitionVersionInfo Info(Definition d, DefinitionVersion v) =>
        new(v.VersionNumber, v.Status, v.ContentHash, v.ChangeSummary, v.ClonedFromVersionId is { } c ? d.Versions.FirstOrDefault(x => x.DefinitionVersionId == c)?.VersionNumber : null,
            v.CreatedAtUtc, v.ValidatedAtUtc, v.PublishedAtUtc, v.PublishedBy, v.RetiredAtUtc, v.Revision, v.CreatedBy);

    private static DefinitionVersionPayload Payload(Definition d, DefinitionVersion v) => new(Info(d, v), v.PayloadJson);

    private static DefinitionSummary Summary(Definition d, int? published, bool hasDraft) =>
        new(d.DefinitionId, d.Kind, d.Key, d.AppKey, d.Origin, d.TitleJson, d.DescriptionJson, published, hasDraft, d.IsCustomized, d.Revision, d.CreatedAtUtc);

    private static DefinitionDetail Detail(Definition d) =>
        new(Summary(d, d.PublishedVersion?.VersionNumber ?? d.Versions.FirstOrDefault(v => v.DefinitionVersionId == d.PublishedVersionId)?.VersionNumber, OpenDraft(d) != null),
            d.Versions.OrderBy(v => v.VersionNumber).Select(v => Info(d, v)).ToList());
}
