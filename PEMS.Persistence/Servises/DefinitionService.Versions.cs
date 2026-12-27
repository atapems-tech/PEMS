using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;
using DetailOutcome = PEMS.Application.Definitions.DefinitionOutcome<PEMS.Application.Definitions.DefinitionDetail>;

namespace PEMS.Persistence.Services;

/// <summary>The versions of a definition: how one is made, checked, published, taken out of publication and saved, what follows a save, and the canonical
/// text its hash is of.</summary>
public sealed partial class DefinitionService
{
    private const int MaxDiffEntries = 200;
    private const string ShippedSummary = "Shipped with the product";

    private IQueryable<Definition> Rows(bool tracking)
    {
        IQueryable<Definition> rows = _db.Definitions.Include(d => d.Versions).Include(d => d.PublishedVersion);
        return tracking ? rows : rows.AsNoTracking();
    }

    private Task<Definition?> LoadAsync(int id, bool tracking, CancellationToken ct) => Rows(tracking).FirstOrDefaultAsync(d => d.DefinitionId == id, ct);

    private async Task<(Definition? Def, DefinitionVersion? Draft, DefinitionOutcome<T>? Miss)> LoadDraftAsync<T>(int id, CancellationToken ct)
    {
        var def = await LoadAsync(id, tracking: true, ct);
        if (def == null) return (null, null, DefinitionOutcome<T>.NotFound());
        var draft = OpenDraft(def);
        return draft == null ? (def, null, DefinitionOutcome<T>.Fail(DefinitionFailure.NotFound, "no-draft")) : (def, draft, null);
    }

    private static DefinitionVersion? OpenDraft(Definition d)
        => d.Versions.FirstOrDefault(v => v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated);

    private static DefinitionVersion? ShippedOf(Definition def) => def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.ShippedVersionId);

    /// <summary>
    /// SCRUM-1273: the product's version that <paramref name="version"/> brings: itself, or the one it was merged from. Null for a customer's version and
    /// for one that is not newer than the shipped version the definition already has.
    /// </summary>
    private static DefinitionVersion? ProductOf(Definition def, DefinitionVersion version)
    {
        var product = version.IsShipped ? version : def.Versions.FirstOrDefault(v => v.IsShipped && v.DefinitionVersionId == version.ClonedFromVersionId);
        return product != null && product.VersionNumber > (ShippedOf(def)?.VersionNumber ?? 0) ? product : null;
    }

    // ------------------------------------------------------------------ checks

    /// <summary>SCRUM-1315: a kind the store accepts: a registered kind, or one of the four container kinds (a flow has no handler of its own; what it
    /// holds is checked by its old kind).</summary>
    private bool Known(string kind) => _kinds.ContainsKey(kind) || DefinitionSections.IsContainerKind(kind);

    private static DefinitionFieldError UnknownKind(string pointer, string kind)
        => Err(pointer, "unknown-kind", "Def_Err_UnknownKind", $"'{kind}' is not a registered definition kind.", $"«{kind}» نوع تعریف ثبت‌شده‌ای نیست.");

    private IReadOnlyList<DefinitionFieldError> Check(string kind, string canonicalPayload)
    {
        if (DefinitionMembers.ContainerErrors(kind, canonicalPayload, _kinds, _limits) is { } errors) return errors;   // SCRUM-1315
        return _kinds.TryGetValue(kind, out var k) ? k.Validate(canonicalPayload, _limits) : [UnknownKind("/kind", kind)];
    }

    /// <summary>SCRUM-1262: the findings of the keyed checks of the definition's kind (<see cref="DefinitionMembers.KeyedErrorsAsync"/>) on
    /// <paramref name="payloadJson"/>.</summary>
    private Task<IReadOnlyList<DefinitionFieldError>> KeyedErrorsAsync(Definition def, string payloadJson, CancellationToken ct)
        => DefinitionMembers.KeyedErrorsAsync(def.AppKey, def.Kind, def.Key, payloadJson, _keyedChecks, ct);

    // ------------------------------------------------------------------ making and publishing a version

    private (Definition Def, DefinitionVersion First) AddDefinition(ShippedDefinition d, DefinitionOrigin origin, string? summary, DateTime now, string actor)
    {
        var def = new Definition
        {
            Kind = d.Kind, Key = d.Key, AppKey = d.AppKey, Origin = origin, TitleJson = d.TitleJson, DescriptionJson = d.DescriptionJson,
                CreatedAtUtc = now, CreatedBy = actor,
        };
        var first = NewVersion(1, d.PayloadJson, summary, now, actor, null);
        (first.TitleJson, first.DescriptionJson) = (d.TitleJson, d.DescriptionJson);
        def.Versions.Add(first);
        _db.Definitions.Add(def);
        return (def, first);
    }

    /// <summary>The next version of <paramref name="def"/>, a draft until it is published.</summary>
    private DefinitionVersion AddVersion(Definition def, string canonicalPayload, string? summary, DateTime now, string actor, int? clonedFrom)
    {
        var next = NewVersion(def.Versions.Max(v => v.VersionNumber) + 1, canonicalPayload, summary, now, actor, clonedFrom);
        next.Definition = def;
        _db.DefinitionVersions.Add(next);
        return next;
    }

    private static DefinitionVersion NewVersion(int number, string canonicalPayload, string? summary, DateTime now, string actor, int? clonedFrom) => new()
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

    private void MarkValidated(DefinitionVersion v, string actor)
    {
        v.Status = DefinitionStatus.Validated;
        v.ValidatedAtUtc = _clock.GetUtcNow().UtcDateTime;
        v.ValidatedBy = actor;
    }

    private async Task ReplaceReferencesAsync(DefinitionVersion v, string kind, CancellationToken ct)
    {
        if (v.DefinitionVersionId != 0)
            _db.DefinitionReferences.RemoveRange(await _db.DefinitionReferences.Where(r => r.FromVersionId == v.DefinitionVersionId).ToListAsync(ct));
        foreach (var r in ReferencesOf(kind, v.PayloadJson).Distinct())
            v.References.Add(new DefinitionReference { ToKind = r.ToKind, ToKey = r.ToKey, Role = r.Role });
    }

    /// <summary>What publish and the rollbacks end with: <paramref name="version"/> is served from now on, also from the container of
    /// <paramref name="fold"/>, it is saved, and its followers are told.</summary>
    private async Task<DetailOutcome> PublishAndTellAsync(Definition def, DefinitionVersion version, Fold? fold, string actor, CancellationToken ct,
        bool envelopeAlreadyTouched = false)
    {
        MarkValidated(version, actor);
        await ReplaceReferencesAsync(version, def.Kind, ct);
        var before = def.PublishedVersion?.PayloadJson;
        if (fold != null && !await ApplyFoldAsync(fold, def, version, actor, ct)) return DetailOutcome.Stale();
        await PublishVersionAsync(def, version, actor, ct, envelopeAlreadyTouched);
        return await ChangedAsync(def, before, await SaveDetailAsync(def, ct, evictKind: def.Kind, alsoEvict: fold?.Container.Kind), actor, ct);
    }

    private async Task PublishVersionAsync(Definition def, DefinitionVersion next, string actor, CancellationToken ct, bool envelopeAlreadyTouched = false)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        if (def.PublishedVersion is { } old)
        {
            old.Status = DefinitionStatus.Retired;
            old.RetiredAtUtc = now;
            // SCRUM-1223: a rollback to a version brings back the title it was served with; a shipped version keeps the title of the product
            if (!old.IsShipped && (next.TitleJson ?? old.TitleJson) != null) (old.TitleJson, old.DescriptionJson) = (def.TitleJson, def.DescriptionJson);
        }
        if (next.TitleJson is { } title) (def.TitleJson, def.DescriptionJson) = (title, next.DescriptionJson);
        next.Status = DefinitionStatus.Published;
        next.PublishedAtUtc = now;
        next.PublishedBy = actor;
        def.PublishedVersion = next;
        if (!envelopeAlreadyTouched) Touch(def, def.Revision);
        if (ProductOf(def, next) is { } product) (def.Origin, def.ShippedVersionId) = (DefinitionOrigin.System, product.DefinitionVersionId);
        if (def.Origin == DefinitionOrigin.System && def.ShippedVersionId is { } shipped)
        {
            var shippedHash = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == shipped)?.ContentHash;
            def.IsCustomized = shippedHash != null && shippedHash != next.ContentHash;
        }
        await BumpStampAsync(def.Kind, ct);
    }

    /// <summary>Takes a row out of publication. Nothing is deleted: the row, its versions and its grants stay, and a rollback brings it back.</summary>
    private void Unpublish(Definition def, DateTime now)
    {
        def.PublishedVersion!.Status = DefinitionStatus.Retired;
        def.PublishedVersion.RetiredAtUtc = now;
        def.PublishedVersion = null;
        def.PublishedVersionId = null;
        Touch(def, def.Revision);
    }

    /// <summary>
    /// The other instances read the definitions of <paramref name="kind"/> again once this is saved. Once per save: a publish that goes into a container of
    /// the same kind asks twice, and a second step would compare with a value the database does not have yet.
    /// </summary>
    private async Task BumpStampAsync(string kind, CancellationToken ct)
    {
        var stamp = await _db.DefinitionStamps.FindAsync([kind], ct);
        if (stamp == null) _db.DefinitionStamps.Add(new DefinitionStamp { Kind = kind, Value = 1 });
        else if (_db.Entry(stamp).State == EntityState.Unchanged) stamp.Value++;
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

    // ------------------------------------------------------------------ saving and what follows

    private async Task<bool> SaveAsync(CancellationToken ct)
    {
        try { await _db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); return false; }   // also a row someone else changed meanwhile
    }

    /// <summary>Saves a new version before it is published, since the definition points at its id: retired, so that it stands beside an open draft of the
    /// customer (one is allowed).</summary>
    private Task<bool> SaveApartAsync(DefinitionVersion version, CancellationToken ct)
    {
        version.Status = DefinitionStatus.Retired;
        return SaveAsync(ct);
    }

    private async Task<DetailOutcome> SaveDetailAsync(Definition def, CancellationToken ct, string? evictKind = null, string? alsoEvict = null)
    {
        if (!await SaveAsync(ct)) return DetailOutcome.Stale();
        if (evictKind != null) _store.Evict(evictKind);
        if (alsoEvict != null) _store.Evict(alsoEvict);   // SCRUM-1315: the container an old-key publish went into
        if (evictKind != null && def.PublishedVersion is { } published)   // a publish or a rollback: SCRUM-1252, what follows it
        {
            var targets = new List<(string Kind, string Key)> { (def.Kind, def.Key) };
            // SCRUM-1315: a container's head under another kind or key (a flow's workflow, a model's record type) is published with it, so what follows its
            // publish follows too
            if (ContainerOf(def.Kind, published.PayloadJson) is { } container && DefinitionSections.Head(def.Kind, def.Key, container) is { } head
                && (head.Kind, head.Key) != (def.Kind, def.Key))
                targets.Add((head.Kind, head.Key));
            foreach (var (kind, key) in targets)
                foreach (var hook in _published)
                    await FollowAsync($"{kind} {key}", token => hook.PublishedAsync(kind, key, def.AppKey, published.PublishedBy ?? "system", token), ct);
        }
        return DetailOutcome.Ok(Detail(def));
    }

    /// <summary>
    /// SCRUM-767: tells what follows a publish once which definitions it changed: a container's members and head that differ, or a row of an old kind
    /// itself (its repeated publish applies it again, as before). Not inside a change set: the set tells it for all its drafts after its transaction committed.
    /// </summary>
    private async Task<DetailOutcome> ChangedAsync(Definition def, string? beforeJson, DetailOutcome saved, string actor, CancellationToken ct)
    {
        if (!saved.Success || _changed.Count == 0 || DefinitionPublishScope.Current is not null || def.PublishedVersion is not { } published) return saved;
        static SectionedDefinition Itself(Definition d, string json) => new(d.Kind, d.Key, json, null, null, null, "", d.AppKey);
        var changed = DefinitionSections.IsContainerKind(def.Kind) ? DefinitionMembers.Changed(def.Kind, def.Key, beforeJson, published.PayloadJson)
            : [new ChangedDefinition(def.Kind, def.Key, beforeJson is null ? null : Itself(def, beforeJson), Itself(def, published.PayloadJson))];
        if (changed.Count == 0) return saved;
        foreach (var hook in _changed)
            await FollowAsync($"{def.Kind} {def.Key}", async token => { await hook.ChangedAsync(changed, actor, token); return []; }, ct);
        return saved;
    }

    /// <summary>
    /// Runs one hook after a publish. What it could not do fails a change set as a whole (SCRUM-1257). Outside one the publish is final: a request that
    /// ended does not stop the hook, and a problem opens the install again, so that the next start repeats it (SCRUM-1397).
    /// </summary>
    private async Task FollowAsync(string what, Func<CancellationToken, Task<IReadOnlyList<string>>> hook, CancellationToken ct)
    {
        var set = DefinitionPublishScope.Current;
        string? failed;
        try { failed = (await hook(set is null ? CancellationToken.None : ct)).FirstOrDefault(p => !InstallNote.Is(p)); }
        catch (Exception ex) when (set is null || ex is not OperationCanceledException)
        {
            _log?.LogError(ex, "What follows the publish of {Definition} failed.", what);
            failed = ex.GetBaseException().Message;
        }
        if (failed is null) return;
        if (set is not null) { set.Fail($"{what}: {failed}"); return; }
        try
        {
            _db.ChangeTracker.Clear();   // the hook may have left what it could not save
            await InstallRecord.ReopenAsync(_db, $"{what} was published: {failed}", CancellationToken.None);
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "The next start could not be told to repeat what follows the publish of {Definition}: {Problem}", what, failed);
        }
    }

    /// <summary>SCRUM-1257: what follows a saved or discarded draft (each hook logs its own problems; the draft stands).</summary>
    private async Task DraftedAsync(Definition def, DefinitionVersion draft, string actor, CancellationToken ct, bool discarded = false)
    {
        foreach (var hook in _drafted)
        {
            try
            {
                await hook.DraftedAsync(new DefinitionDraft(def.Kind, def.Key, def.AppKey, draft.VersionNumber, draft.PayloadJson, draft.ContentHash,
                    draft.ChangeSummary, actor, discarded), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
    }

    // ------------------------------------------------------------------ the shipped version a customer's one is of

    public async Task<DefinitionOutcome<DefinitionUpstream>> GetUpstreamAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return DefinitionOutcome<DefinitionUpstream>.NotFound();
        var shipped = ShippedOf(def);
        if (def.Origin != DefinitionOrigin.System || shipped == null || def.PublishedVersion is not { } published)
            return DefinitionOutcome<DefinitionUpstream>.NotFound();

        // the shipped version the customer's published version descends from: follow ClonedFromVersionId back to a version made by shipping
        var basedOn = BasedOnShipped(def, published);
        var upstreamChanged = def.IsCustomized && basedOn != null && basedOn != shipped.VersionNumber;
        return Upstream(def.IsCustomized, upstreamChanged, shipped.VersionNumber, basedOn, published.VersionNumber, published.PayloadJson, shipped.PayloadJson);
    }

    private static DefinitionOutcome<DefinitionUpstream> Upstream(bool customized, bool upstreamChanged, int shippedVersion, int? basedOn, int publishedVersion,
        string publishedJson, string shippedJson)
    {
        var diff = new List<DefinitionDiffEntry>();
        if (customized) DiffNode("", JsonNode.Parse(publishedJson), JsonNode.Parse(shippedJson), diff, MaxDiffEntries);
        return DefinitionOutcome<DefinitionUpstream>.Ok(new DefinitionUpstream(customized, upstreamChanged, shippedVersion, basedOn, publishedVersion, diff, diff.Count >= MaxDiffEntries));
    }

    private static int? BasedOnShipped(Definition def, DefinitionVersion from)
    {
        var seen = new HashSet<int>();
        for (var v = from; v != null && seen.Add(v.DefinitionVersionId);
            v = v.ClonedFromVersionId is { } id ? def.Versions.FirstOrDefault(x => x.DefinitionVersionId == id) : null)
            // the summary: a version of before SCRUM-1273
            if (v.IsShipped || v.ChangeSummary?.StartsWith(ShippedSummary, StringComparison.Ordinal) == true) return v.VersionNumber;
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
        into.Add(new DefinitionDiffEntry(pointer.Length == 0 ? "/" : pointer,
            published is null ? "added-upstream" : shipped is null ? "removed-upstream" : "changed", a, b));
    }

    // ------------------------------------------------------------------ texts

    private static string? Trim(string? s, int max) => s == null ? null : (s.Length <= max ? s : s[..max]);

    private static DefinitionFieldError Err(string pointer, string code, string key, string message, string? messageFa = null)
        => new(pointer, code, key, message, messageFa);

    private static DefinitionFieldError NotAnObject() => Err("", "type", "Def_Err_Type", "The payload must be a JSON object.", "محتوا باید یک شیء JSON باشد.");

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

    public static string Hash(string canonical) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

    /// <summary>Compact JSON with sorted property names; limits on size, depth and shape (must be an object).</summary>
    private string? Canonicalize(string? json, out DefinitionFieldError? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = Err("", "required", "Def_Err_Required", "The payload is required.", "محتوا الزامی است."); return null; }
        if (Encoding.UTF8.GetByteCount(json) > _limits.MaxPayloadBytes)
        {
            error = Err("", "too-large", "Def_Err_TooLarge", $"The payload is larger than {_limits.MaxPayloadBytes} bytes.",
                $"محتوا بزرگ‌تر از {_limits.MaxPayloadBytes} بایت است.");
            return null;
        }
        JsonNode? node;
        try { node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = _limits.MaxJsonDepth }); }
        catch (JsonException ex) { error = Err("", "malformed", "Def_Err_Malformed", ex.Message); return null; }
        if (node is not JsonObject) { error = NotAnObject(); return null; }
        return Sort(node)!.ToJsonString(CanonicalOptions);
    }

    /// <summary>The canonical text of a stored payload (its limits were checked when it was stored).</summary>
    private static string Canonical(string payloadJson) => Sort(JsonNode.Parse(payloadJson))!.ToJsonString(CanonicalOptions);

    private static readonly JsonSerializerOptions CanonicalOptions = new() { WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonNode? Sort(JsonNode? n) => n switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
        JsonArray a => new JsonArray(a.Select(x => Sort(x)).ToArray()),
        null => null,
        _ => n.DeepClone(),
    };

    private static DefinitionVersionInfo Info(Definition d, DefinitionVersion v) =>
        new(v.VersionNumber, v.Status, v.ContentHash, v.ChangeSummary,
            v.ClonedFromVersionId is { } c ? d.Versions.FirstOrDefault(x => x.DefinitionVersionId == c)?.VersionNumber : null,
            v.CreatedAtUtc, v.ValidatedAtUtc, v.PublishedAtUtc, v.PublishedBy, v.RetiredAtUtc, v.Revision, v.CreatedBy);

    private static DefinitionVersionPayload Payload(Definition d, DefinitionVersion v) => new(Info(d, v), v.PayloadJson);

    private static DefinitionSummary Summary(Definition d, int? published, bool hasDraft) =>
        new(d.DefinitionId, d.Kind, d.Key, d.AppKey, d.Origin, d.TitleJson, d.DescriptionJson, published, hasDraft, d.IsCustomized, d.Revision, d.CreatedAtUtc);

    private static DefinitionDetail Detail(Definition d) =>
        new(Summary(d, d.PublishedVersion?.VersionNumber ?? d.Versions.FirstOrDefault(v => v.DefinitionVersionId == d.PublishedVersionId)?.VersionNumber,
            OpenDraft(d) != null),
            d.Versions.OrderBy(v => v.VersionNumber).Select(v => Info(d, v)).ToList());
}
