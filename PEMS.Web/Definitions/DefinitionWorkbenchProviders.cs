using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-449, 450, 451, 455: the definition workbench reads definitions as grid rows, so its list, details, usage and storage pages are stored pages over these data sources (entity-list, record-view,
// entity-chart): nothing about the workbench is a compiled screen. Each data source definition names a permission (Definitions.View); the providers only shape rows.

internal static class WorkbenchRows
{
    /// <summary>A title of a definition (a language map or a plain string) in the language of the request.</summary>
    public static string Title(string titleJson, string culture)
    {
        try
        {
            using var doc = JsonDocument.Parse(titleJson);
            if (doc.RootElement.ValueKind == JsonValueKind.String) return doc.RootElement.GetString() ?? "";
            foreach (var k in new[] { culture, "fa", "en" })
                if (doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())) return v.GetString()!;
        }
        catch (JsonException) { }
        return "";
    }

    public static string FilterValue(GridDataRequest request, string field)
        => request.Grid.Filters.FirstOrDefault(f => f.Field == field && f.Op == "eq")?.Value ?? "";

    /// <summary>SCRUM-1316: the index of the stored containers (<see cref="DefinitionSectionIndex"/>): the store's cached one, else one built from the database.</summary>
    public static async Task<DefinitionSectionIndex> SectionsAsync(IServiceProvider services, PEMSDbContext db, CancellationToken ct)
        => services.GetService<PEMS.Persistence.Services.DefinitionStore>() is { } store ? await store.SectionsAsync(ct) : await PEMS.Persistence.Services.DefinitionStore.BuildSectionsAsync(db, ct);
}

/// <summary>The definitions of the store as rows: <c>ref</c> (appKey:kind:key, the id of a row), key, kind, appKey, title, origin, publishedVersion, hasDraft, isCustomized, revision, createdAt. Filters kind, appKey and ref; the search matches key and title.</summary>
/// <remarks>
/// SCRUM-767: a definition a stored container holds is a row under its old kind and key, with the version, the draft and the revision of its container; its archived old row (an upgraded database)
/// is not a second one. It is customized when it differs from the shipped one itself, not when another part of its container does.
/// </remarks>
public sealed class DefinitionsGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definitions";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        var kind = WorkbenchRows.FilterValue(request, "kind");
        var appKey = WorkbenchRows.FilterValue(request, "appKey");
        var reference = ServedDefinitions.Plain(WorkbenchRows.FilterValue(request, "ref"));   // SCRUM-1358: the editor's stored view comes here with its mark; the list knows the definition
        if (reference.Split(':', 3) is [var refApp, var refKind, { Length: > 0 }] && kind.Length == 0 && appKey.Length == 0) (appKey, kind) = (refApp, refKind);
        var search = (request.Grid.Search ?? "").Trim();

        Task<DefinitionPageResult> RowsAsync(string? ofKind, string? ofApp, string? text) => definitions.ListAsync(new DefinitionListQuery(ofKind, ofApp, text, null, [], 1, int.MaxValue), ct);
        var found = (await RowsAsync(kind.Length == 0 ? null : kind, appKey.Length == 0 ? null : appKey, search)).Items.ToDictionary(d => (d.AppKey, d.Kind, d.Key), d => new ServedDefinition(d, null));
        var index = await WorkbenchRows.SectionsAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), ct);
        var members = index.All.Where(h => !h.SameRow && (kind.Length == 0 || h.Definition.Kind == kind) && (appKey.Length == 0 || h.Definition.AppKey == appKey)).ToList();
        if (members.Count > 0)
        {
            var containers = new Dictionary<(string, string, string), DefinitionSummary>();
            foreach (var of in members.Select(h => h.ContainerKind).Distinct(StringComparer.Ordinal).ToList())
                foreach (var c in (await RowsAsync(of, null, null)).Items) containers[(c.AppKey, c.Kind, c.Key)] = c;
            foreach (var held in members)
            {
                var d = held.Definition;
                var archived = found.Remove((d.AppKey, d.Kind, d.Key), out var own) && own!.Row.HasDraft;
                if (!containers.TryGetValue((held.ContainerAppKey, held.ContainerKind, held.ContainerKey), out var container)) continue;
                var served = new ServedDefinition(container with { HasDraft = container.HasDraft || archived }, held);
                if (search.Length == 0 || d.Key.Contains(search, StringComparison.OrdinalIgnoreCase) || Titles(served.Summary.TitleJson).Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase)))
                    found[(d.AppKey, d.Kind, d.Key)] = served;
            }
        }
        var matching = found.Where(f => reference.Length == 0 || $"{f.Key.AppKey}:{f.Key.Kind}:{f.Key.Key}" == reference)
            .OrderBy(f => f.Key.Kind, StringComparer.Ordinal).ThenBy(f => f.Key.Key, StringComparer.Ordinal).ThenBy(f => f.Key.AppKey, StringComparer.Ordinal).Select(f => f.Value).ToList();

        var rows = new List<object>();
        foreach (var served in matching.Skip((Math.Max(1, request.Grid.Page) - 1) * request.Grid.PageSize).Take(request.Grid.PageSize))
        {
            var d = served.Summary;
            var customized = d.IsCustomized && (!served.IsMember || await definitions.GetHeldUpstreamAsync(served.Held!, ct) is not { Success: true } own || own.Value!.Customized);
            rows.Add(new Dictionary<string, object?>
            {
                ["ref"] = $"{d.AppKey}:{d.Kind}:{d.Key}", ["key"] = d.Key, ["kind"] = d.Kind, ["appKey"] = d.AppKey, ["title"] = WorkbenchRows.Title(d.TitleJson, request.Culture),
                ["origin"] = d.Origin.ToString(), ["publishedVersion"] = d.PublishedVersion, ["hasDraft"] = d.HasDraft, ["isCustomized"] = customized, ["revision"] = d.Revision,
                ["createdAt"] = d.CreatedAtUtc.ToString("s", System.Globalization.CultureInfo.InvariantCulture)
            });
        }
        return (rows, matching.Count);
    }

    /// <summary>The texts of a title in every language it has (a title inside a container may be stored with escapes, so its JSON cannot be searched).</summary>
    private static IEnumerable<string> Titles(string titleJson)
        => ServedDefinitions.Parse(titleJson) is { } texts ? texts.Select(t => t.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : "") : [WorkbenchRows.Title(titleJson, "en")];
}

/// <summary>
/// One row per registered definition kind (SCRUM-451, 455): <c>kind</c>, <c>owner</c> (where the kind lives), <c>definitions</c>, <c>published</c>, <c>drafts</c>, <c>versions</c>, <c>payloadBytes</c> (published payloads). The list of
/// kinds, their counts and their size on disk are one data source: the kind catalog and the storage report.
/// </summary>
public sealed class DefinitionKindsGridProvider(IServiceScopeFactory scopes, DefinitionOwnership ownership) : IGridDataProvider
{
    public string Key => "definition-kinds";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var kinds = scope.ServiceProvider.GetServices<IDefinitionKind>();
        // SCRUM-1316: counted as the definitions are served: an old definition a stored container gives counts under its old kind (its own row is archived), and a container as a row of
        // its kind (model, flow, screen, module); one (appKey, key) counts once
        var names = kinds.Select(k => k.Key).Concat(DefinitionSections.ContainerKinds).Distinct(StringComparer.Ordinal).ToList();
        var index = await WorkbenchRows.SectionsAsync(scope.ServiceProvider, db, ct);
        var served = await PEMS.Persistence.Services.DefinitionStore.PublishedOfKindsAsync(db, index, names, ct);
        var stored = await db.Definitions.AsNoTracking().Select(d => new { d.Kind, d.AppKey, d.Key, Published = d.PublishedVersionId != null }).ToListAsync(ct);
        var perKind = names.Select(k => new
        {
            Kind = k,
            Definitions = stored.Where(d => d.Kind == k).Select(d => (d.AppKey, d.Key)).Concat(index.All.Where(h => h.Definition.Kind == k).Select(h => (h.Definition.AppKey, h.Definition.Key))).Distinct().Count(),
            Published = served.Where(d => d.Kind == k).Select(d => (d.AppKey, d.Key))
                .Concat(stored.Where(d => d.Kind == k && d.Published && index.IsContainer(k, d.Key, d.AppKey)).Select(d => (d.AppKey, d.Key))).Distinct().Count(),
        }).ToList();
        var versions = await db.DefinitionVersions.AsNoTracking().GroupBy(v => v.Definition!.Kind)
            .Select(g => new { Kind = g.Key, Versions = g.Count(), Drafts = g.Count(v => v.Status == PEMS.Domain.Entities.Definitions.DefinitionStatus.Draft || v.Status == PEMS.Domain.Entities.Definitions.DefinitionStatus.Validated) }).ToListAsync(ct);
        var bytes = await db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null).GroupBy(d => d.Kind).Select(g => new { Kind = g.Key, Bytes = g.Sum(d => d.PublishedVersion!.PayloadJson.Length) }).ToListAsync(ct);

        var rows = names.OrderBy(k => k, StringComparer.Ordinal).Select(k =>
        {
            var c = perKind.FirstOrDefault(x => x.Kind == k); var v = versions.FirstOrDefault(x => x.Kind == k); var b = bytes.FirstOrDefault(x => x.Kind == k);
            return (object)new Dictionary<string, object?>
            {
                ["kind"] = k, ["owner"] = ownership.OwnerOf(k).ToString(), ["definitions"] = c?.Definitions ?? 0, ["published"] = c?.Published ?? 0,
                ["drafts"] = v?.Drafts ?? 0, ["versions"] = v?.Versions ?? 0, ["payloadBytes"] = b?.Bytes ?? 0
            };
        }).ToList();
        return (rows, rows.Count);
    }
}

/// <summary>Where a definition is used (SCRUM-450): the definitions whose published version points at the kind and key of the filters <c>toKind</c> and <c>toKey</c>, or of <c>ref</c> (appKey:kind:key): <c>fromKind</c>, <c>fromKey</c>, <c>role</c>.</summary>
/// <remarks>SCRUM-767: asked of <see cref="IDefinitionImpact.UsedByAsync"/>, which names the definition inside a container that points there, not the container.</remarks>
public sealed class DefinitionUsagesGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-usages";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var toKind = WorkbenchRows.FilterValue(request, "toKind");
        var toKey = WorkbenchRows.FilterValue(request, "toKey");
        if (toKind.Length == 0 && toKey.Length == 0 && ServedDefinitions.Plain(WorkbenchRows.FilterValue(request, "ref")).Split(':', 3) is [_, var refKind, var refKey]) (toKind, toKey) = (refKind, refKey);
        if (toKind.Length == 0 || toKey.Length == 0) return ([], 0);
        using var scope = scopes.CreateScope();
        var users = await scope.ServiceProvider.GetRequiredService<IDefinitionImpact>().UsedByAsync(toKind, toKey, ct);
        var page = Math.Max(1, request.Grid.Page);
        return (users.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize)
            .Select(x => (object)new Dictionary<string, object?> { ["fromKind"] = x.Kind, ["fromKey"] = x.Key, ["role"] = x.Role, ["ref"] = x.Kind + ":" + x.Key }).ToList(), users.Count);
    }
}

/// <summary>
/// The heaviest definitions (SCRUM-455): one row per definition with <c>ref</c>, <c>kind</c>, <c>key</c>, <c>versions</c>, <c>publishedBytes</c>, <c>totalBytes</c> (every version), ordered by total size, so growth is visible where it
/// happens. Versions are kept forever; nothing here deletes.
/// </summary>
public sealed class DefinitionLargestGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-largest";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var rows = await db.DefinitionVersions.AsNoTracking().GroupBy(v => new { v.Definition!.Kind, v.Definition.Key, v.Definition.AppKey })
            .Select(g => new { g.Key.Kind, g.Key.Key, g.Key.AppKey, Versions = g.Count(), TotalBytes = g.Sum(v => v.PayloadJson.Length) })
            .OrderByDescending(x => x.TotalBytes).Take(Math.Max(1, request.Grid.PageSize)).ToListAsync(ct);
        IReadOnlyList<object> items = rows.Select(x => (object)new Dictionary<string, object?>
            { ["ref"] = $"{x.AppKey}:{x.Kind}:{x.Key}", ["kind"] = x.Kind, ["key"] = x.Key, ["versions"] = x.Versions, ["totalBytes"] = x.TotalBytes }).ToList();
        return (items, items.Count);
    }
}

/// <summary>
/// Growth of the definition store per month (SCRUM-786): one row per month of version creation with <c>month</c> (yyyy-MM), <c>versions</c> created and <c>bytes</c> of their payloads, newest first. Read only; nothing here deletes.
/// </summary>
public sealed class DefinitionGrowthGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-growth";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var rows = await db.DefinitionVersions.AsNoTracking().GroupBy(v => new { v.CreatedAtUtc.Year, v.CreatedAtUtc.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Versions = g.Count(), Bytes = g.Sum(v => v.PayloadJson.Length) })
            .OrderByDescending(x => x.Year).ThenByDescending(x => x.Month).Take(Math.Max(1, request.Grid.PageSize)).ToListAsync(ct);
        IReadOnlyList<object> items = rows.Select(x => (object)new Dictionary<string, object?>
            { ["month"] = $"{x.Year:0000}-{x.Month:00}", ["versions"] = x.Versions, ["bytes"] = x.Bytes }).ToList();
        return (items, items.Count);
    }
}

/// <summary>
/// The health of the definition store (SCRUM-786): rows <c>metric</c>, <c>value</c>, <c>note</c>: the policy (<c>Definitions:RetainRetiredVersions</c>, only <c>forever</c>), the total size of every version, the warning size
/// (<c>Definitions:StorageWarnMb</c>, default 1024) and whether it is exceeded, and the cache counters of this process (hits, misses, stamp reads, evictions).
/// </summary>
public sealed class DefinitionHealthGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public const int DefaultWarnMb = 1024;
    public string Key => "definition-health";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The warning size in MB from the setting; a missing or invalid value is the default.</summary>
    public static int WarnMb(string? setting) => int.TryParse(setting, out var mb) && mb > 0 ? mb : DefaultWarnMb;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var total = await db.DefinitionVersions.AsNoTracking().SumAsync(v => (long)v.PayloadJson.Length, ct);
        var warnMb = WarnMb(config["Definitions:StorageWarnMb"]);
        var exceeded = total > warnMb * 1024L * 1024L;
        var hits = PEMS.Persistence.Services.DefinitionCacheStats.Hits;
        var misses = PEMS.Persistence.Services.DefinitionCacheStats.Misses;
        var rate = hits + misses == 0 ? "" : $"{100.0 * hits / (hits + misses):0.0}%";
        object Row(string metric, object? value, string note = "") => new Dictionary<string, object?> { ["metric"] = metric, ["value"] = value?.ToString() ?? "", ["note"] = note };
        IReadOnlyList<object> items =
        [
            Row("retainRetiredVersions", config["Definitions:RetainRetiredVersions"] ?? "forever", "retired versions are kept forever; nothing deletes a version"),
            Row("totalBytes", total, "payload size of every version"),
            Row("warnMb", warnMb, "Definitions:StorageWarnMb"),
            Row("warning", exceeded ? "yes" : "no", exceeded ? $"the store is above {warnMb} MB: plan the archive decision (ADR-0010 section 5)" : ""),
            Row("cacheHits", hits, "this process, since start"),
            Row("cacheMisses", misses, rate),
            Row("stampReads", PEMS.Persistence.Services.DefinitionCacheStats.StampReads),
            Row("evictions", PEMS.Persistence.Services.DefinitionCacheStats.Evictions, "publishes seen by this process"),
        ];
        return (items, items.Count);
    }
}

/// <summary>
/// Missing translations of published definitions (SCRUM-419, 609): every language map (an object with <c>en</c> or <c>fa</c>) of a published form, page or menu whose other language is empty or absent is one row: <c>ref</c>,
/// <c>kind</c>, <c>key</c>, <c>path</c> in the payload, <c>missing</c> (the language), <c>shown</c> (the text a user sees through the fallback). Filter <c>kind</c> narrows to one kind.
/// </summary>
public sealed class DefinitionTranslationsGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    private static readonly string[] Languages = ["en", "fa"];
    public string Key => "definition-translations";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var kind = WorkbenchRows.FilterValue(request, "kind");
        // SCRUM-1316: the definitions as they are served, the ones the stored containers give included (their own rows are archived), by their old kind and key
        var published = await PEMS.Persistence.Services.DefinitionStore.PublishedOfKindsAsync(db, await WorkbenchRows.SectionsAsync(scope.ServiceProvider, db, ct), kind == "" ? new[] { "form", "page", "menu" } : new[] { kind }, ct);
        var rows = new List<object>();
        foreach (var d in published)
        {
            try
            {
                using var doc = JsonDocument.Parse(d.PayloadJson);
                Walk(doc.RootElement, "", (path, missing, shown) => rows.Add(new Dictionary<string, object?>
                    { ["ref"] = $"{d.AppKey}:{d.Kind}:{d.Key}", ["kind"] = d.Kind, ["key"] = d.Key, ["path"] = path, ["missing"] = missing, ["shown"] = shown }));
            }
            catch (JsonException) { }
        }
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    private static void Walk(JsonElement e, string path, Action<string, string, string> found)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            var isMap = e.EnumerateObject().Any(p => Languages.Contains(p.Name)) && e.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.String);
            if (isMap)
            {
                foreach (var lang in Languages)
                {
                    var has = e.TryGetProperty(lang, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString());
                    if (!has)
                    {
                        var other = Languages.First(l => l != lang);
                        found(path.Length == 0 ? "/" : path, lang, e.TryGetProperty(other, out var o) ? o.GetString() ?? "" : "");
                    }
                }
                return;
            }
            foreach (var p in e.EnumerateObject()) Walk(p.Value, path + "/" + p.Name, found);
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var item in e.EnumerateArray()) Walk(item, path + "/" + i++, found);
        }
    }
}

/// <summary>
/// The parts of one definition as rows for the designers (SCRUM-439, 604, 606, 607, 608) and the generic editor (SCRUM-1200): filter <c>ref</c> (appKey:kind:key) and <c>pointer</c> (a JSON Pointer to a list or an
/// object, default /fields). The open draft is read when there is one, otherwise the published version. A list gives one row per item, an object one row per property (<c>index</c> is the property name).
/// Columns: <c>rowId</c>, <c>index</c>, <c>summary</c>, <c>json</c> (SCRUM-439), and for the editor <c>path</c> (the pointer of the row), <c>type</c> (<see cref="DefinitionValueTypes"/>), <c>en</c> and <c>fa</c>
/// (the two languages of a text, side by side), <c>problem</c> (the first finding of the kind's validator at or under the row), <c>openUrl</c> (an object or a list) and <c>editUrl</c> (the form for its type).
/// </summary>
public sealed class DefinitionPayloadGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-payload";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        var pointer = WorkbenchRows.FilterValue(request, "pointer");
        if (pointer.Length == 0) pointer = "/fields";
        using var scope = scopes.CreateScope();
        var (served, version) = await DefinitionEditorPayload.LoadAsync(scope.ServiceProvider.GetRequiredService<IDefinitionService>(), reference, ct);
        if (served is null || version?.Document is not { } document || DefinitionEditorPayload.Parse(document) is not { } root) return ([], 0);
        var problems = await DefinitionEditorProblems.OfAsync(scope.ServiceProvider, served.Summary, document, ct);
        var rows = Rows(reference, pointer, JsonPointer.Resolve(root, pointer), problems, at => DefinitionParts.ShortOf(served.Summary.Kind, root, at) is not null);
        // SCRUM-1358: the sections of a stored container come in the catalog's order, whatever order the row keeps them in (a name the catalog does not know comes last)
        if (JsonPointer.Segments(pointer).Count == 0 && root is JsonObject sections && DefinitionCatalog.Sections.TryGetValue(served.Summary.Kind, out var order)
            && DefinitionSections.IsSectioned(served.Summary.Kind, sections))
        {
            var places = order.Select((name, at) => (name, at)).ToDictionary(p => p.name, p => p.at, StringComparer.Ordinal);
            rows = rows.OrderBy(r => places.GetValueOrDefault((string)((Dictionary<string, object?>)r)["index"]!, int.MaxValue)).ToList();
        }
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    /// <summary>
    /// The rows of the node at <paramref name="pointer"/>: one per item of a list or property of an object; nothing for a single value. In a list <paramref name="shortens"/>
    /// tells, a plain text is a part written short (a column by its field alone), so it is edited as one.
    /// </summary>
    public static List<object> Rows(string reference, string pointer, JsonNode? node, IReadOnlyList<DefinitionFieldError> problems, Func<string, bool>? shortens = null)
    {
        var rows = new List<object>();
        if (node is JsonArray array)
            for (var i = 0; i < array.Count; i++) rows.Add(Row(i.ToString(), array[i], reference, pointer, problems, shortens));
        else if (node is JsonObject obj)
            foreach (var p in obj) rows.Add(Row(p.Key, p.Value, reference, pointer, problems, shortens));
        return rows;
    }

    private static object Row(string index, JsonNode? item, string reference, string pointer, IReadOnlyList<DefinitionFieldError> problems, Func<string, bool>? shortens)
    {
        string summary = item is JsonObject o
            ? (o["name"] ?? o["key"] ?? o["id"] ?? o["component"] ?? o["title"])?.ToString() ?? ""
            : item?.ToString() ?? "";
        var path = JsonPointer.Append(pointer, index);
        var type = DefinitionValueTypes.Of(item);
        var texts = type == DefinitionValueTypes.Texts ? (JsonObject)item! : null;
        // a list of parts is opened, not edited as a whole; a part written short is edited as a part
        var part = type == DefinitionValueTypes.List ? !DefinitionParts.IsPlain(item) || shortens?.Invoke(path) == true : type == DefinitionValueTypes.Text && shortens?.Invoke(path) == true;
        var problem = problems.FirstOrDefault(p => p.Pointer == path || p.Pointer.StartsWith(path + "/", StringComparison.Ordinal));
        return new Dictionary<string, object?>
        {
            ["rowId"] = reference + "|" + pointer + "|" + index, ["index"] = index, ["summary"] = summary, ["json"] = item?.ToJsonString() ?? "null",
            ["path"] = path, ["type"] = type,
            ["en"] = texts?["en"]?.GetValue<string>() ?? "", ["fa"] = texts?["fa"]?.GetValue<string>() ?? "",
            ["problem"] = problem is null ? "" : (problem.Pointer == path ? problem.Message : $"{problem.Pointer}: {problem.Message}"),
            ["openUrl"] = type is DefinitionValueTypes.Object or DefinitionValueTypes.List ? DefinitionEditorLinks.Open(reference, path) : "",
            ["editUrl"] = part && type == DefinitionValueTypes.List ? "" : DefinitionEditorLinks.Edit(reference, path, part ? DefinitionValueTypes.Object : type, pointer),
            ["jsonUrl"] = DefinitionEditorLinks.Json(reference, path, pointer)
        };
    }
}

/// <summary>The operations of the product as rows for the action designer picker (SCRUM-606): <c>ref</c> (Model.Action), <c>model</c>, <c>action</c>, <c>permission</c>, <c>arguments</c> (the names the operation takes).</summary>
public sealed class OperationCatalogGridProvider(OperationCatalog catalog) : IGridDataProvider
{
    public string Key => "operation-catalog";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var search = (request.Grid.Search ?? "").Trim();
        var all = catalog.Describe().Where(o => search.Length == 0 || o.Model.Contains(search, StringComparison.OrdinalIgnoreCase) || o.Action.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        var page = Math.Max(1, request.Grid.Page);
        IReadOnlyList<object> rows = all.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize)
            .Select(o => (object)new Dictionary<string, object?> { ["ref"] = o.Model + "." + o.Action, ["model"] = o.Model, ["action"] = o.Action, ["permission"] = o.Permission ?? "", ["arguments"] = string.Join(", ", o.Arguments) }).ToList();
        return Task.FromResult((rows, all.Count));
    }
}

/// <summary>
/// The arguments of one operation as rows for the action designer (SCRUM-811): filter <c>ref</c> = <c>Model.Action</c>; one row per argument with <c>argument</c>, <c>source</c> (the source the designer suggests: <c>context:userName</c>
/// for <c>actor</c> and <c>userName</c>, <c>context:roles</c> for <c>roles</c>, else <c>field:name</c> of the same name) and the <c>json</c> of the whole arguments object, so an action is written without guessing a name.
/// </summary>
public sealed class OperationArgumentsGridProvider(OperationCatalog catalog) : IGridDataProvider
{
    public string Key => "operation-arguments";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The source a designer suggests for an argument by its name.</summary>
    public static string Suggest(string argument) => argument switch
    {
        "actor" or "userName" or "performedBy" => "context:userName",
        "roles" => "context:roles",
        "employeeId" => "context:employeeId",
        "culture" => "context:culture",
        _ => "field:" + argument,
    };

    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        var dot = reference.IndexOf('.');
        var operation = dot <= 0 ? null : catalog.Describe().FirstOrDefault(o => o.Model == reference[..dot] && o.Action == reference[(dot + 1)..]);
        if (operation is null) return Task.FromResult(((IReadOnlyList<object>)[], 0));
        var json = "{ " + string.Join(", ", operation.Arguments.Select(a => $"\"{a}\": \"{Suggest(a)}\"")) + " }";
        IReadOnlyList<object> rows = operation.Arguments.Select(a => (object)new Dictionary<string, object?> { ["argument"] = a, ["source"] = Suggest(a), ["json"] = json }).ToList();
        return Task.FromResult((rows, rows.Count));
    }
}

/// <summary>
/// The items of a menu definition as an indented tree (SCRUM-813): filter <c>ref</c> = <c>appKey:menu:key</c> (the published version, or the draft with <c>draft</c> = <c>1</c>); rows <c>id</c> (<c>ref|/items|index</c>, the row id of the
/// designer move buttons), <c>key</c>, <c>title</c> (indented by depth), <c>parent</c>, <c>order</c>, <c>target</c>.
/// </summary>
public sealed class MenuTreeGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "menu-tree";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The items in tree order (children after their parent, siblings by order then key) with their depth; an item whose parent does not exist is shown at the top level. Pure.</summary>
    public static IReadOnlyList<(int Index, JsonElement Item, int Depth)> Walk(JsonElement items)
    {
        var list = items.EnumerateArray().Select((e, i) => (Index: i, Item: e)).ToList();
        string? KeyOf(JsonElement e) => e.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
        string? ParentOf(JsonElement e) => e.TryGetProperty("parent", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        int OrderOf(JsonElement e) => e.TryGetProperty("order", out var o) && o.TryGetInt32(out var n) ? n : 0;
        var keys = list.Select(x => KeyOf(x.Item)).Where(k => k != null).ToHashSet(StringComparer.Ordinal);
        var result = new List<(int, JsonElement, int)>();
        var seen = new HashSet<int>();
        void Add(string? parent, int depth)
        {
            foreach (var x in list.Where(x => (parent is null ? ParentOf(x.Item) is null || !keys.Contains(ParentOf(x.Item)!) : ParentOf(x.Item) == parent)).OrderBy(x => OrderOf(x.Item)).ThenBy(x => KeyOf(x.Item), StringComparer.Ordinal))
            {
                if (!seen.Add(x.Index) || depth > 8) continue;
                result.Add((x.Index, x.Item, depth));
                if (KeyOf(x.Item) is { } k) Add(k, depth + 1);
            }
        }
        Add(null, 0);
        return result;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        if (reference.Length == 0) return ([], 0);
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        var id = await HistoryRows.FindAsync(definitions, reference, ct);
        if (id is null) return ([], 0);
        var payload = WorkbenchRows.FilterValue(request, "draft") == "1" ? await definitions.GetDraftAsync(id.Value, ct) : null;
        if (payload is null || !payload.Success)
        {
            var detail = await definitions.GetAsync(id.Value, ct);
            if (!detail.Success || detail.Value!.Summary.PublishedVersion is not { } published) return ([], 0);
            payload = await definitions.GetVersionAsync(id.Value, published, ct);
            if (!payload.Success) return ([], 0);
        }
        using var doc = JsonDocument.Parse(payload.Value!.PayloadJson);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return ([], 0);
        string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var rows = Walk(items).Select(w =>
        {
            var title = w.Item.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.Object ? (t.TryGetProperty(request.Culture, out var tl) && tl.ValueKind == JsonValueKind.String ? tl.GetString() : t.TryGetProperty("en", out var te) ? te.GetString() : "") : Text(w.Item, "titleKey");
            var target = Text(w.Item, "page") is { Length: > 0 } pg ? "/p/" + pg : Text(w.Item, "form") is { Length: > 0 } fm ? "/f/" + fm : Text(w.Item, "url");
            return (object)new Dictionary<string, object?>
            {
                ["id"] = reference + "|/items|" + w.Index, ["key"] = Text(w.Item, "key"), ["title"] = new string('\u00A0', w.Depth * 4) + title, ["parent"] = Text(w.Item, "parent"),
                ["order"] = w.Item.TryGetProperty("order", out var o) && o.TryGetInt32(out var n) ? n : 0, ["target"] = target, ["depth"] = w.Depth,
            };
        }).ToList();
        return (rows, rows.Count);
    }
}

/// <summary>
/// Who may design and who may publish (SCRUM-813): one row per role with <c>role</c>, <c>view</c>, <c>create</c>, <c>edit</c>, <c>approve</c> (yes or no, from the permission matrix through the same access check the pages use) and
/// <c>separation</c>: <c>one person can design and publish</c> when the role holds both Edit and Approve (the two-person rule, SCRUM-808, is what stops the author publishing a protected definition), <c>designs only</c>, <c>publishes only</c> or empty.
/// </summary>
public sealed class DefinitionSodGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-sod";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The separation note of a role from what it may do. Pure.</summary>
    public static string Separation(bool edit, bool approve) => edit && approve ? "one person can design and publish" : edit ? "designs only" : approve ? "publishes only" : "";

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var access = scope.ServiceProvider.GetRequiredService<IDefinitionAccess>();
        var roles = await db.Roles.AsNoTracking().Select(r => r.Name!).OrderBy(n => n).ToListAsync(ct);
        var rows = new List<object>();
        foreach (var role in roles)
        {
            async Task<bool> Can(string action) => await access.CanOpenAsync("Definitions." + action, [role], ct);
            bool view = await Can("View"), create = await Can("Create"), edit = await Can("Edit"), approve = await Can("Approve");
            if (!view && !create && !edit && !approve) continue;
            string YesNo(bool b) => b ? "yes" : "no";
            rows.Add(new Dictionary<string, object?> { ["role"] = role, ["view"] = YesNo(view), ["create"] = YesNo(create), ["edit"] = YesNo(edit), ["approve"] = YesNo(approve), ["separation"] = Separation(edit, approve) });
        }
        return (rows, rows.Count);
    }
}
