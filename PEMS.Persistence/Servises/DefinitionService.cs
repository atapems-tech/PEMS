using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using DetailOutcome = PEMS.Application.Definitions.DefinitionOutcome<PEMS.Application.Definitions.DefinitionDetail>;
using VersionOutcome = PEMS.Application.Definitions.DefinitionOutcome<PEMS.Application.Definitions.DefinitionVersionPayload>;

namespace PEMS.Persistence.Services;

/// <summary>
/// The write path of the definition store (SCRUM-434, ADR-0010/0011): draft → validated → published → retired, rollback by republishing,
/// optimistic concurrency by revision numbers, kind validation, references, per-kind cache stamps. The REST API is its only caller.
/// Its parts: the edits (here), the versions and their saving, the definitions a container holds, and the shipping.
/// </summary>
public sealed partial class DefinitionService : IDefinitionService, IDefinitionShipper, IDefinitionPreflight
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
        IOrderedQueryable<Definition> By<T>(Expression<Func<Definition, T>> column, bool desc) => ordered is null
            ? desc ? rows.OrderByDescending(column) : rows.OrderBy(column)
            : desc ? ordered.ThenByDescending(column) : ordered.ThenBy(column);
        foreach (var (field, desc) in q.Sort)
            ordered = field.ToLowerInvariant() switch
            {
                "key" => By(d => d.Key, desc),
                "kind" => By(d => d.Kind, desc),
                "createddate" => By(d => d.CreatedAtUtc, desc),
                _ => ordered,
            };
        ordered = ordered == null ? rows.OrderBy(d => d.Kind).ThenBy(d => d.Key) : ordered.ThenBy(d => d.DefinitionId);
        return new DefinitionPageResult(await SummariesAsync(ordered.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize), ct), total);
    }

    public async Task<DefinitionSummary?> FindAsync(string appKey, string kind, string key, CancellationToken ct = default)
        => (await SummariesAsync(_db.Definitions.AsNoTracking().Where(d => d.AppKey == appKey && d.Kind == kind && d.Key == key), ct)).FirstOrDefault(d => d.Key == key);

    private static async Task<List<DefinitionSummary>> SummariesAsync(IQueryable<Definition> rows, CancellationToken ct)
    {
        var page = await rows.Select(d => new
        {
            d,
            Published = d.PublishedVersion != null ? (int?)d.PublishedVersion.VersionNumber : null,
            HasDraft = d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated),
        }).ToListAsync(ct);
        return page.Select(x => Summary(x.d, x.Published, x.HasDraft)).ToList();
    }

    public async Task<DetailOutcome> GetAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        return def == null ? DetailOutcome.NotFound() : DetailOutcome.Ok(Detail(def));
    }

    public async Task<VersionOutcome> GetVersionAsync(int id, int versionNumber, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        var v = def?.Versions.FirstOrDefault(x => x.VersionNumber == versionNumber);
        return v == null ? VersionOutcome.NotFound() : VersionOutcome.Ok(Payload(def!, v));
    }

    public async Task<VersionOutcome> GetDraftAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return VersionOutcome.NotFound();
        var draft = OpenDraft(def);
        return draft == null ? VersionOutcome.Fail(DefinitionFailure.NotFound, "no-draft") : VersionOutcome.Ok(Payload(def, draft));
    }

    // ------------------------------------------------------------------ writes

    public async Task<DetailOutcome> CreateAsync(CreateDefinition c, string actor, CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        var appKey = string.IsNullOrWhiteSpace(c.AppKey) ? "core" : c.AppKey.Trim();
        var kind = (c.Kind ?? "").Trim();
        var key = (c.Key ?? "").Trim();
        if (!Known(kind)) errors.Add(UnknownKind("/kind", kind));
        if (key.Length is 0 or > 200 || !KeyPattern.IsMatch(key)) errors.Add(Err("/key", "invalid-key", "Def_Err_InvalidKey", "Use lower-case letters, digits and . _ - (for example work-orders.list)."));
        if (appKey.Length > 100 || !AppKeyPattern.IsMatch(appKey)) errors.Add(Err("/appKey", "invalid-app-key", "Def_Err_InvalidAppKey", "Use lower-case letters, digits and -."));
        CheckTexts(c.TitleJson, c.DescriptionJson, errors);
        var canonical = Canonicalize(c.PayloadJson, out var payloadError);
        if (payloadError != null) errors.Add(payloadError with { Pointer = "/payload" });
        if (errors.Count > 0) return DetailOutcome.Invalid(errors);

        if (await _db.Definitions.AnyAsync(d => d.AppKey == appKey && d.Kind == kind && d.Key == key, ct))
            return DetailOutcome.Fail(DefinitionFailure.Conflict, "duplicate-key");

        var (def, first) = AddDefinition(new(kind, key, appKey, c.TitleJson, c.DescriptionJson, canonical!), DefinitionOrigin.Customer, c.ChangeSummary, DateTime.UtcNow, actor);
        if (!await SaveAsync(ct)) return DetailOutcome.Fail(DefinitionFailure.Conflict, "duplicate-key");
        await DraftedAsync(def, first, actor, ct);
        return DetailOutcome.Ok(Detail(def));
    }

    public async Task<DetailOutcome> UpdateEnvelopeAsync(int id, string titleJson, string? descriptionJson, long expectedRevision, string actor, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return DetailOutcome.NotFound();
        var errors = new List<DefinitionFieldError>();
        CheckTexts(titleJson, descriptionJson, errors);
        if (errors.Count > 0) return DetailOutcome.Invalid(errors);
        if (def.Revision != expectedRevision) return DetailOutcome.Stale();

        Touch(def, expectedRevision);
        def.TitleJson = titleJson;
        def.DescriptionJson = descriptionJson;
        return await SaveDetailAsync(def, ct);
    }

    private static void CheckTexts(string titleJson, string? descriptionJson, List<DefinitionFieldError> errors)
    {
        if (!IsJsonValue(titleJson)) errors.Add(Err("/title", "invalid-json", "Def_Err_InvalidJson", "The title must be a string or a language map."));
        if (descriptionJson != null && !IsJsonValue(descriptionJson)) errors.Add(Err("/description", "invalid-json", "Def_Err_InvalidJson", "The description must be a string or a language map."));
    }

    public async Task<VersionOutcome> CreateDraftAsync(int id, int? fromVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return VersionOutcome.NotFound();
        if (def.Revision != expectedEnvelopeRevision) return VersionOutcome.Stale();
        if (OpenDraft(def) != null) return VersionOutcome.Fail(DefinitionFailure.Conflict, "draft-exists");
        var source = fromVersion is { } n ? def.Versions.FirstOrDefault(v => v.VersionNumber == n && v.Status is DefinitionStatus.Published or DefinitionStatus.Retired) : def.PublishedVersion;
        // SCRUM-1315: an archived old row that a stored container holds opens its draft from what the container holds now (its publish goes back into the container)
        var held = source == null && fromVersion == null ? await HeldAsync(def, ct) : null;
        if (source == null && held == null) return VersionOutcome.Fail(DefinitionFailure.Conflict, fromVersion != null ? "version-not-found" : "no-published-version");

        Touch(def, expectedEnvelopeRevision);
        var draft = source != null
            ? AddVersion(def, source.PayloadJson, $"Draft from version {source.VersionNumber}", DateTime.UtcNow, actor, source.DefinitionVersionId)
            : AddVersion(def, held!.Definition.PayloadJson, $"Draft from the {held.ContainerKind} {held.ContainerKey}", DateTime.UtcNow, actor, null);
        if (!await SaveAsync(ct)) return VersionOutcome.Stale();
        await DraftedAsync(def, draft, actor, ct);
        return VersionOutcome.Ok(Payload(def, draft));
    }

    public async Task<VersionOutcome> SaveDraftAsync(int id, string payloadJson, string? changeSummary, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionVersionPayload>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return VersionOutcome.Stale();
        var canonical = Canonicalize(payloadJson, out var error);
        if (error != null) return VersionOutcome.Invalid(new[] { error with { Pointer = "/payload" } });

        Touch(draft, expectedDraftRevision);
        draft.PayloadJson = canonical!;
        draft.ContentHash = Hash(canonical!);
        draft.Status = DefinitionStatus.Draft;
        draft.ValidatedAtUtc = null;
        draft.ValidatedBy = null;
        if (changeSummary != null) draft.ChangeSummary = Trim(changeSummary, 500);
        _db.DefinitionReferences.RemoveRange(_db.DefinitionReferences.Where(r => r.FromVersionId == draft.DefinitionVersionId));
        if (!await SaveAsync(ct)) return VersionOutcome.Stale();
        await DraftedAsync(def!, draft, actor, ct);
        return VersionOutcome.Ok(Payload(def!, draft));
    }

    public async Task<VersionOutcome> ValidateAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionVersionPayload>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return VersionOutcome.Stale();
        var errors = await DraftErrorsAsync(def!, draft.PayloadJson, null, ct);
        if (errors.Count > 0) return VersionOutcome.Invalid(errors);

        Touch(draft, expectedDraftRevision);
        MarkValidated(draft, actor);
        await ReplaceReferencesAsync(draft, def!.Kind, ct);
        if (!await SaveAsync(ct)) return VersionOutcome.Stale();
        return VersionOutcome.Ok(Payload(def, draft));
    }

    /// <inheritdoc />
    public async Task<VersionOutcome> CheckDraftAsync(int id, IReadOnlyCollection<int>? together = null, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return VersionOutcome.NotFound();
        if (OpenDraft(def) is not { } draft) return VersionOutcome.Fail(DefinitionFailure.NotFound, "no-draft");
        var errors = await DraftErrorsAsync(def, draft.PayloadJson, together, ct);
        if (errors.Count == 0 && (await PlaceAsync(def, draft.PayloadJson, ct)).Problem is { } problem) errors = [problem];
        return errors.Count > 0 ? VersionOutcome.Invalid(errors) : VersionOutcome.Ok(Payload(def, draft));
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

    public async Task<DetailOutcome> PublishAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionDetail>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return DetailOutcome.Stale();
        var errors = await DraftErrorsAsync(def!, draft.PayloadJson, DefinitionPublishScope.Current?.Drafts, ct);
        if (errors.Count > 0) return DetailOutcome.Invalid(errors);
        var (fold, sectioned, problem) = await PlaceAsync(def!, draft.PayloadJson, ct);
        if (problem != null) return DetailOutcome.Invalid([problem]);

        Touch(draft, expectedDraftRevision);
        if (sectioned != null)
        {
            draft.PayloadJson = sectioned;
            draft.ContentHash = Hash(sectioned);
        }
        return await PublishAndTellAsync(def!, draft, fold, actor, ct);
    }

    public async Task<DetailOutcome> RollbackAsync(int id, int toVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default, string? changeSummary = null)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return DetailOutcome.NotFound();
        if (def.Revision != expectedEnvelopeRevision) return DetailOutcome.Stale();
        var target = def.Versions.FirstOrDefault(v => v.VersionNumber == toVersion);
        if (target == null || target.Status is DefinitionStatus.Draft or DefinitionStatus.Validated)
            return DetailOutcome.Fail(DefinitionFailure.Conflict, "version-not-found");
        if (target.DefinitionVersionId == def.PublishedVersionId) return DetailOutcome.Fail(DefinitionFailure.Conflict, "already-published");
        var errors = Check(def.Kind, target.PayloadJson);
        if (errors.Count > 0) return DetailOutcome.Invalid(errors);
        // SCRUM-767: a version of before the move has no place in a container the product ships without a document of its own; a container of the customer's own goes back to what it was
        if (DefinitionPublishScope.Current is not { Undoing: true } && ShippedOf(def) is { } product
            && DefinitionSections.IsStoredContainer(def.Kind, product.PayloadJson) && FlatOverContainer(def, target.PayloadJson) is { } flat)
            return DetailOutcome.Invalid([flat]);
        var (fold, restored, problem) = await PlaceAsync(def, target.PayloadJson, ct);
        if (problem != null) return DetailOutcome.Invalid([problem]);

        Touch(def, expectedEnvelopeRevision);
        var copy = AddVersion(def, restored ?? target.PayloadJson, changeSummary ?? $"Rollback to version {target.VersionNumber}", DateTime.UtcNow, actor, target.DefinitionVersionId);
        copy.PayloadSchemaVersion = target.PayloadSchemaVersion;
        return await PublishAndTellAsync(def, copy, fold, actor, ct, envelopeAlreadyTouched: true);
    }

    public async Task<DetailOutcome> ResetToShippedAsync(int id, long expectedEnvelopeRevision, string actor, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return DetailOutcome.NotFound();
        var shipped = ShippedOf(def);
        if (def.Origin != DefinitionOrigin.System || shipped == null) return DetailOutcome.Fail(DefinitionFailure.Conflict, "not-shipped");
        if (def.Revision != expectedEnvelopeRevision) return DetailOutcome.Stale();
        if (shipped.DefinitionVersionId == def.PublishedVersionId || !def.IsCustomized) return DetailOutcome.Fail(DefinitionFailure.Conflict, "already-published");   // the published payload already is the shipped one
        return await RollbackAsync(id, shipped.VersionNumber, expectedEnvelopeRevision, actor, ct);
    }

    public async Task<DetailOutcome> DiscardDraftAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default)
    {
        var (def, draft, miss) = await LoadDraftAsync<DefinitionDetail>(id, ct);
        if (miss != null) return miss;
        if (draft!.Revision != expectedDraftRevision) return DetailOutcome.Stale();
        // A definition must keep at least one version: the only version (never published) cannot be discarded, delete the definition instead (not offered yet).
        if (def!.Versions.Count == 1) return DetailOutcome.Fail(DefinitionFailure.Conflict, "only-version");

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
        var payloads = package.Items.Select((_, i) => ImportedPayload(package.Items, i, errors)).ToList();
        if (errors.Count > 0) return DefinitionOutcome<DefinitionImportResult>.Invalid(errors);

        var kinds = package.Items.Select(i => i.Kind).Distinct().ToList();
        var keys = package.Items.Select(i => i.Key).Distinct().ToList();
        var rows = (await _db.Definitions.Include(d => d.Versions).Where(d => kinds.Contains(d.Kind) && keys.Contains(d.Key)).ToListAsync(ct)).ToDictionary(d => (d.AppKey, d.Kind, d.Key));
        var pending = new List<Definition>();
        var updated = 0;
        var now = DateTime.UtcNow;
        foreach (var (item, canonical) in package.Items.Zip(payloads))
        {
            var summary = $"Imported (version {item.VersionNumber} of the source)";
            if (rows.TryGetValue((item.AppKey, item.Kind, item.Key), out var def))
            {
                if (OpenDraft(def) != null)
                    return DefinitionOutcome<DefinitionImportResult>.Invalid([Err($"/items/{pending.Count}/key", "draft-exists", "Def_Err_DraftExists", "This definition has an open draft; publish or discard it first.")]);
                Touch(def, def.Revision);
                AddVersion(def, canonical!, summary, now, actor, null);
                updated++;
            }
            else (def, _) = AddDefinition(new(item.Kind, item.Key, item.AppKey, item.TitleJson, item.DescriptionJson, canonical!), DefinitionOrigin.Customer, summary, now, actor);
            pending.Add(def);
        }
        if (!await SaveAsync(ct)) return DefinitionOutcome<DefinitionImportResult>.Stale();
        foreach (var def in pending)   // SCRUM-1257: an imported draft of the four kinds joins the importer's open change set, so it goes through the same check and publish
            if (OpenDraft(def) is { } draft) await DraftedAsync(def, draft, actor, ct);
        return DefinitionOutcome<DefinitionImportResult>.Ok(new DefinitionImportResult(pending.Count - updated, updated, pending.Select(d => d.DefinitionId).ToList()));
    }

    /// <summary>The canonical payload of item <paramref name="i"/> of a package; what is wrong with the item goes into <paramref name="errors"/>.</summary>
    private string? ImportedPayload(IReadOnlyList<DefinitionPackageItem> items, int i, List<DefinitionFieldError> errors)
    {
        var item = items[i];
        var at = $"/items/{i}";
        if (!Known(item.Kind)) errors.Add(UnknownKind(at + "/kind", item.Kind));
        if (item.Key.Length is 0 or > 200 || !KeyPattern.IsMatch(item.Key)) errors.Add(Err(at + "/key", "invalid-key", "Def_Err_InvalidKey", "The key is not valid."));
        if (item.AppKey.Length is 0 or > 100 || !AppKeyPattern.IsMatch(item.AppKey)) errors.Add(Err(at + "/appKey", "invalid-app-key", "Def_Err_InvalidAppKey", "The app key is not valid."));
        if (!IsJsonValue(item.TitleJson)) errors.Add(Err(at + "/title", "invalid-json", "Def_Err_InvalidJson", "The title must be a string or a language map."));
        var canonical = Canonicalize(item.PayloadJson, out var error);
        if (error != null) { errors.Add(error with { Pointer = at + "/payload" }); return null; }
        if (!string.Equals(Hash(canonical!), item.ContentHash, StringComparison.OrdinalIgnoreCase))
            errors.Add(Err(at + "/contentHash", "hash-mismatch", "Def_Err_Hash", "The payload does not match its content hash; the package was changed."));
        if (Known(item.Kind)) errors.AddRange(Check(item.Kind, canonical!).Select(e => e with { Pointer = at + "/payload" + e.Pointer }));
        if (items.Take(i).Any(o => o.AppKey == item.AppKey && o.Kind == item.Kind && o.Key == item.Key))
            errors.Add(Err(at + "/key", "duplicate-in-package", "Def_Err_Duplicate", "The same definition appears twice in the package."));
        return canonical;
    }
}
