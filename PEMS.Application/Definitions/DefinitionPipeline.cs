using System.Diagnostics;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

// who owns a definition kind, and the run-time pipeline every page and form goes through.

/// <summary>Where a kind of definition lives. Exactly one owner per kind; there is no second copy anywhere.</summary>
public enum DefinitionOwner
{
    /// <summary>Not owned: nothing is stored or served for the kind.</summary>
    None,
    /// <summary>JSON files in the data layer (Sprint 2; the UI kinds are born here).</summary>
    Files,
    /// <summary>The definition tables (ADR-0010).</summary>
    Database,
    /// <summary>Produced at start-up from code (for example the entity definitions from the EF model); read-only.</summary>
    Generated,
    /// <summary>Kept in its own tables and read by its own service (for example workflows); not routed through the definition store.</summary>
    Native
}

/// <summary>
/// The ownership list, one owner per kind. The defaults are the owner's list of 2026-11-16; <c>Definitions:Ownership:{kind}</c> may change one value
/// (the cutover of a kind in Sprint 3 changes <c>files</c> to <c>database</c>), and a kind can only ever have the one value it is given.
/// </summary>
public sealed class DefinitionOwnership
{
    private readonly Dictionary<string, DefinitionOwner> _owners;

    public static readonly IReadOnlyDictionary<string, DefinitionOwner> Defaults = new Dictionary<string, DefinitionOwner>(StringComparer.Ordinal)
    {
        // every UI kind is read from the definition tables; the product's own definitions are installed there by SystemDefinitionSeeder. A kind can still be
        // set to files for development (Definitions:Ownership:{kind}=files, hot reload of a folder); one owner per kind, never both.
        ["layout"] = DefinitionOwner.Database, ["page"] = DefinitionOwner.Database, ["form"] = DefinitionOwner.Database, ["view"] = DefinitionOwner.Database,
        ["dashboard"] = DefinitionOwner.Database, ["action"] = DefinitionOwner.Database, ["data-source"] = DefinitionOwner.Database,
        ["option-set"] = DefinitionOwner.Database, ["menu"] = DefinitionOwner.Database, ["route"] = DefinitionOwner.Database,
            ["component"] = DefinitionOwner.Database,
        // the kinds of module-as-data (ADR-0017) and the theme are shipped into the definition tables like the UI kinds, so the database serves them too;
        // without an owner the runtime store gave nothing for them (no record type, workflow, permission set, reference data or help article reached the
        // engines)
        ["record-type"] = DefinitionOwner.Database, ["reference-data"] = DefinitionOwner.Database, ["permission-set"] = DefinitionOwner.Database,
        ["workflow"] = DefinitionOwner.Database, ["theme"] = DefinitionOwner.Database,
        ["module"] = DefinitionOwner.Database,   // the switch of a module is data
        ["model"] = DefinitionOwner.Database, ["screen"] = DefinitionOwner.Database,   // two of the four kinds of the redesign (module and workflow are above)
        ["entity"] = DefinitionOwner.Generated, ["workflow-ref"] = DefinitionOwner.Native
    };

    public DefinitionOwnership(IReadOnlyDictionary<string, string>? overrides = null)
    {
        _owners = new Dictionary<string, DefinitionOwner>(Defaults, StringComparer.Ordinal);
        if (overrides is null) return;
        foreach (var (kind, value) in overrides)
        {
            if (!Enum.TryParse<DefinitionOwner>(value, ignoreCase: true, out var owner))
                throw new InvalidOperationException($"Definitions:Ownership:{kind} = \"{value}\" is not one of none, files, database, generated, native.");
            _owners[kind] = owner;
        }
    }

    public DefinitionOwner OwnerOf(string kind) => _owners.TryGetValue(kind, out var o) ? o : DefinitionOwner.None;
    public IReadOnlyDictionary<string, DefinitionOwner> All => _owners;

    /// <summary>
    /// reading a kind from the files is the development hot reload only; every other environment reads the database.
    /// Outside Development a kind owned by <c>files</c> stops the start with the kinds and the setting named, in English and Persian.
    /// </summary>
    public void EnsureAllowedIn(bool isDevelopment)
    {
        if (isDevelopment) return;
        var kinds = _owners.Where(p => p.Value == DefinitionOwner.Files).Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (kinds.Count == 0) return;
        var list = string.Join(", ", kinds);
        throw new InvalidOperationException(
            $"Definitions:Ownership sets {list} to files: reading definitions from files is for Development only; this environment reads them from the "
                + $"database. Remove Definitions__Ownership__{{kind}}=files. "
           
            + $"| خواندن تعریف‌ها ({list}) از فایل فقط در محیط توسعه مجاز است. تنظیم Definitions__Ownership__{{kind}}=files را حذف کنید.");
    }
}

/// <summary>The one store the runtime reads: each kind is routed to its single owner; a kind nobody serves gives nothing.</summary>
public sealed class RoutedDefinitionStore(DefinitionOwnership ownership, IReadOnlyDictionary<DefinitionOwner, IDefinitionStore> providers) : IDefinitionStore
{
    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        if (!providers.TryGetValue(ownership.OwnerOf(kind), out var provider)) return null;
        var found = await provider.GetPublishedAsync(kind, key, appKey, ct);
        // a details page not stored is served from the details block of its list page; a stored one wins
        if (found is null && kind == "page" && PageDetails.TryListKey(key, out var listKey)
            && await provider.GetPublishedAsync(kind, listKey, appKey, ct) is { } list)
            found = PageDetails.Derive(list);
        return found;
    }

    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        if (!providers.TryGetValue(ownership.OwnerOf(kind), out var provider)) return [];
        var all = await provider.ListPublishedAsync(kind, appKey, ct);
        return kind == "page" ? PageDetails.WithDerived(all) : all;   // the route rule, the menus and the designers see the held details pages too
    }
}

public enum PipelineStatus { Ok, NotFound, Forbidden }

/// <summary>What one request asks of the pipeline: which definition, for whom, in which language.</summary>
public sealed record PipelineRequest(string Kind, string Key, string AppKey, string Culture, IReadOnlyCollection<string> Roles, string? UserName = null,
    IReadOnlyDictionary<string, string>? Parameters = null);

/// <summary>
/// The definition for this request: a private copy of the published payload that the hydrators may fill (<see cref="Hydrated"/>); the cached published
/// definition is never touched, so it can be shared by every user.
/// </summary>
public sealed class ResolvedDefinition(PublishedDefinition source, JsonNode payload)
{
    public PublishedDefinition Source { get; } = source;
    public JsonNode Payload { get; } = payload;
    /// <summary>What the hydrators resolved for this request (option lists, lookups, current values), by the id of the thing they belong to.</summary>
    public IDictionary<string, object?> Hydrated { get; } = new Dictionary<string, object?>(StringComparer.Ordinal);
    /// <summary>What the hydrators loaded for this request (option lists, options, rows ...), reported next to the stage timings .</summary>
    public IDictionary<string, int> Counts { get; } = new Dictionary<string, int>(StringComparer.Ordinal);
}

public sealed record PipelineResult(PipelineStatus Status, ResolvedDefinition? Resolved, IReadOnlyDictionary<string, TimeSpan> Timings,
    IReadOnlyDictionary<string, int>? CountsOrNull = null)
{
    public IReadOnlyDictionary<string, int> Counts => CountsOrNull ?? new Dictionary<string, int>();
    public bool Ok => Status == PipelineStatus.Ok;
}

/// <summary>Stage 2: may this user open the page or form? Asked before any data is read.</summary>
public interface IDefinitionAccess
{
    /// <param name="permission">The definition's <c>permission</c> ("Module.Action"), null when the definition names none.</param>
    Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default);

    /// <summary>The same question for a known definition, so the grants kept in the database for its key and roles can add to or take from the permission's
    /// answer. The default ignores the grants.</summary>
    Task<bool> CanOpenAsync(string kind, string key, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
        => CanOpenAsync(permission, roles, ct);

    /// <summary>The same question for a definition that also answers for older keys (the first key is its own): the grants stored for any of them count, a deny
    /// first.</summary>
    Task<bool> CanOpenAsync(string kind, IReadOnlyList<string> keys, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
        => CanOpenAsync(kind, keys[0], permission, roles, ct);

    /// <summary>The same question for a definition converted from another one: a deny stored for the <paramref name="former"/> name still closes it, an allow
    /// stored there opens nothing. Null when it had no other name.</summary>
    Task<bool> CanOpenAsync((string Kind, string Key) own, (string Kind, string Key)? former, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct = default)
        => CanOpenAsync(own.Kind, own.Key, permission, roles, ct);
}

/// <summary>
/// a further check of stage 2 that a definition names in its payload (a page's <c>grant</c>), asked after its permission and grants allowed it. Every caller of
/// the pipeline (the page host, the surface) decides through it, so there is one gate. A gate answers true for a definition that names nothing it checks.
/// </summary>
public interface IDefinitionOpenGate
{
    Task<bool> MayOpenAsync(string kind, string key, JsonNode payload, IReadOnlyCollection<string> roles, CancellationToken ct = default);
}

/// <summary>Stage 3: resolves what the definition declares for this request (options, lookups, values, the parts the user may see). Runs in
/// <see cref="Order"/>, never changes the cached definition.</summary>
public interface IDefinitionHydrator
{
    int Order { get; }
    Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default);
}

/// <summary>
/// Resolve, authorize, hydrate (evaluate and render follow with the expression engine and the page host). The published definition comes from its single owner
/// through <see cref="IDefinitionStore"/>; the time of every stage is returned so the engine can be measured.
/// </summary>
public sealed class DefinitionPipeline(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IDefinitionHydrator> hydrators,
    RenderPlanCache? plans = null,
    IEnumerable<IDefinitionOpenGate>? gates = null)
{
    private readonly IReadOnlyList<IDefinitionOpenGate> _gates = (gates ?? []).ToList();

    private readonly IReadOnlyList<IDefinitionHydrator> _hydrators = hydrators.OrderBy(h => h.Order).ToList();

    /// <summary>Every <see cref="IDefinitionOpenGate"/> allows the definition (true when none is registered).</summary>
    private async Task<bool> GatesAllowAsync(string kind, string key, JsonNode payload, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        foreach (var gate in _gates)
            if (!await gate.MayOpenAsync(kind, key, payload, roles, ct)) return false;
        return true;
    }

    /// <summary>
    /// whether these roles may open the definition at its address: it is published and offered in the asked mode, its permission with its grants and every
    /// <see cref="IDefinitionOpenGate"/> let them in. The one check of the address and of the side menu.
    /// </summary>
    public async Task<bool> MayOpenAsync(PipelineRequest request, CancellationToken ct = default)
        => (await OpenAsync(request, null, ct)).Status == PipelineStatus.Ok;

    /// <summary>The keys whose grants a definition answers to: its own, and in a mode the old key of that mode (<c>{key}-create</c>, <c>{key}-edit</c>) while
    /// no other definition has it.</summary>
    private async Task<IReadOnlyList<string>> GrantedKeysAsync(PublishedDefinition published, string? mode, CancellationToken ct)
        => mode is not null && $"{published.Key}-{mode}" is var old && await store.GetPublishedAsync(published.Kind, old, published.AppKey, ct) is null
            ? [published.Key, old] : [published.Key];

    private sealed record Opened(PipelineStatus Status, PublishedDefinition? Published = null, JsonNode? Payload = null, string? Mode = null);

    /// <summary>Resolve and authorize, with the time of both when <paramref name="timings"/> is given.</summary>
    private async Task<Opened> OpenAsync(PipelineRequest request, Dictionary<string, TimeSpan>? timings, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var published = await store.GetPublishedAsync(request.Kind, request.Key, request.AppKey, ct);
        string? forcedMode = null;
        // an old {base}-create / {base}-edit form key that is no longer stored opens the merged form {base} in that mode (links, bookmarks, customer
        // definitions)
        if (published is null && request.Kind == "form" && FormModes.TryOldKey(request.Key, out var mergedKey, out var oldMode)
            && await store.GetPublishedAsync(request.Kind, mergedKey, request.AppKey, ct) is { } merged
                && FormModes.HasModes(JsonNode.Parse(merged.PayloadJson)))
        { published = merged; forcedMode = oldMode; }
        if (timings is not null) timings["resolve"] = clock.Elapsed;
        if (published is null) return new(PipelineStatus.NotFound);

        // a private copy for this request (from the compiled plan, parsed once per content hash)
        var payload = plans?.Get(published)?.Instantiate() ?? JsonNode.Parse(published.PayloadJson)!;
        string? mode = null;
        if (request.Kind == "form" && FormModes.HasModes(payload))
        {
            mode = FormModes.ModeOf(request.Parameters, forcedMode);
            // a mode the form does not offer ("create": false) is no form at that address
            if (!FormModes.Offers(payload, mode)) return new(PipelineStatus.NotFound, published);
            payload = FormModes.Apply(payload, mode);   // the form as it is in this mode, before authorize and hydrate
        }
        clock.Restart();
        var permission = payload is JsonObject o && o["permission"] is JsonValue pv && pv.TryGetValue<string>(out var p) ? p : null;
        // the grants of the definition found (the merged form for an old key)
        var allowed = await access.CanOpenAsync(request.Kind, await GrantedKeysAsync(published, mode, ct), permission, request.Roles, ct);
        if (allowed) allowed = await GatesAllowAsync(request.Kind, published.Key, payload, request.Roles, ct);
        if (timings is not null) timings["authorize"] = clock.Elapsed;
        return new(allowed ? PipelineStatus.Ok : PipelineStatus.Forbidden, published, payload, mode);
    }

    public async Task<PipelineResult> RunAsync(PipelineRequest request, CancellationToken ct = default)
    {
        var timings = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        var opened = await OpenAsync(request, timings, ct);
        if (opened is not { Status: PipelineStatus.Ok, Published: { } published, Payload: { } payload })
            return new PipelineResult(opened.Status, null, timings, new Dictionary<string, int> { ["definitions"] = opened.Published is null ? 0 : 1 });

        var clock = Stopwatch.StartNew();
        var resolved = new ResolvedDefinition(published, payload);
        if (opened.Mode is not null) resolved.Hydrated[FormModes.Property] = opened.Mode;   // the host takes the title of the mode
        foreach (var hydrator in _hydrators) await hydrator.HydrateAsync(resolved, request, ct);
        timings["hydrate"] = clock.Elapsed;
        var counts = new Dictionary<string, int>(resolved.Counts, StringComparer.Ordinal) { ["definitions"] = 1, ["hydrators"] = _hydrators.Count,
            ["payloadBytes"] = published.PayloadJson.Length };
        if (plans is not null) counts["planCompiles"] = (int)plans.Compiles;
        return new PipelineResult(PipelineStatus.Ok, resolved, timings, counts);
    }
}
