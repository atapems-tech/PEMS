using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The definition workbench reads definitions as grid rows, so its list, details, usage and storage pages are stored pages over these data sources (entity-list,
// record-view, entity-chart).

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
                if (doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()))
                    return v.GetString()!;
        }
        catch (JsonException) { }
        return "";
    }

    public static string FilterValue(GridDataRequest request, string field)
        => request.Grid.Filters.FirstOrDefault(f => f.Field == field && f.Op == "eq")?.Value ?? "";

    /// <summary>The index of the parts (<see cref="DefinitionSectionIndex"/>): the store's cached one, else one built from the database.</summary>
    public static async Task<DefinitionSectionIndex> SectionsAsync(IServiceProvider services, PEMSDbContext db, CancellationToken ct)
        => services.GetService<PEMS.Persistence.Services.DefinitionStore>() is { } store ? await store.SectionsAsync(ct)
            : await PEMS.Persistence.Services.DefinitionStore.BuildSectionsAsync(db, ct);
}

/// <summary>The definitions of the store as rows, the four kinds in their order; the parts they hold are listed when a kind, a reference or a search asks
/// for them. A row is <c>ref</c> (appKey:kind:key, the id of a row), key, kind, appKey, title, origin, publishedVersion, hasDraft,
/// isCustomized, revision, createdAt.</summary>
public sealed class DefinitionsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definitions"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        var kind = WorkbenchRows.FilterValue(request, "kind");
        var appKey = WorkbenchRows.FilterValue(request, "appKey");
        // the editor's stored view comes here with its mark; the list knows the definition
        var reference = ServedDefinitions.Plain(WorkbenchRows.FilterValue(request, "ref"));
        if (reference.Split(':', 3) is [var refApp, var refKind, { Length: > 0 }] && kind.Length == 0 && appKey.Length == 0) (appKey, kind) = (refApp, refKind);
        var search = (request.Grid.Search ?? "").Trim();

        Task<DefinitionPageResult> RowsAsync(string? ofKind, string? ofApp, string? text)
            => definitions.ListAsync(new DefinitionListQuery(ofKind, ofApp, text, null, [], 1, int.MaxValue), ct);
        var found = (await RowsAsync(kind.Length == 0 ? null : kind, appKey.Length == 0 ? null : appKey, search))
            .Items.ToDictionary(d => (d.AppKey, d.Kind, d.Key), d => new ServedDefinition(d, null));
        var index = await WorkbenchRows.SectionsAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), ct);
        var members = kind.Length == 0 && search.Length == 0 ? [] : index.Named.Where(h => !h.SameRow && (kind.Length == 0 || h.Definition.Kind == kind)
            && (appKey.Length == 0 || h.Definition.AppKey == appKey)).ToList();
        var containers = new Dictionary<(string, string, string), DefinitionSummary>();
        foreach (var of in members.Select(h => h.ContainerKind).Distinct(StringComparer.Ordinal).ToList())
            foreach (var c in (await RowsAsync(of, null, null)).Items) containers[(c.AppKey, c.Kind, c.Key)] = c;
        foreach (var held in members) AddMember(found, held, containers, search);
        var matching = found.Where(f => reference.Length == 0 || $"{f.Key.AppKey}:{f.Key.Kind}:{f.Key.Key}" == reference)
            .OrderBy(f => Order(f.Key.Kind)).ThenBy(f => f.Key.Kind, StringComparer.Ordinal).ThenBy(f => f.Key.Key, StringComparer.Ordinal)
            .ThenBy(f => f.Key.AppKey, StringComparer.Ordinal)
            .Select(f => f.Value).ToList();

        var (page, total) = GridRows.Answer(matching.Select(served =>
        {
            var d = served.Summary;
            return new Dictionary<string, object?>
            {
                ["ref"] = $"{d.AppKey}:{d.Kind}:{d.Key}", ["key"] = d.Key, ["kind"] = d.Kind, ["appKey"] = d.AppKey,
                    ["title"] = WorkbenchRows.Title(d.TitleJson, request.Culture),
                ["origin"] = d.Origin.ToString(), ["publishedVersion"] = d.PublishedVersion, ["hasDraft"] = d.HasDraft, ["isCustomized"] = d.IsCustomized,
                    ["revision"] = d.Revision,
                ["createdAt"] = Clock.Local(d.CreatedAtUtc).ToString("s", System.Globalization.CultureInfo.InvariantCulture)
            };
        }), request.Grid with { Search = null }, "kind", "appKey", "ref");
        // a part of a changed definition may itself be as shipped; this reads the shipped one, so it is asked for the page only
        var parts = matching.Where(s => s.IsMember && s.Summary.IsCustomized).ToDictionary(s => $"{s.Summary.AppKey}:{s.Summary.Kind}:{s.Summary.Key}");
        foreach (var row in page.Cast<Dictionary<string, object?>>())
            if (parts.TryGetValue((string)row["ref"]!, out var part) && await definitions.GetHeldUpstreamAsync(part.Held!, ct) is { Success: true } own)
                row["isCustomized"] = own.Value!.Customized;
        return (page, total);
    }

    private static int Order(string kind) => DefinitionSections.ContainerKinds.ToList().IndexOf(kind) is var at and >= 0 ? at : int.MaxValue;

    private static void AddMember(Dictionary<(string AppKey, string Kind, string Key), ServedDefinition> found, HeldDefinition held,
        IReadOnlyDictionary<(string, string, string), DefinitionSummary> containers, string search)
    {
        var d = held.Definition;
        if (!containers.TryGetValue((held.ContainerAppKey, held.ContainerKind, held.ContainerKey), out var container)) return;
        var served = new ServedDefinition(container, held);
        if (search.Length == 0 || d.Key.Contains(search, StringComparison.OrdinalIgnoreCase)
            || Titles(served.Summary.TitleJson).Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase)))
            found[(d.AppKey, d.Kind, d.Key)] = served;
    }

    /// <summary>The texts of a title in every language it has (a title inside a container may be stored with escapes, so its JSON cannot be
    /// searched).</summary>
    private static IEnumerable<string> Titles(string titleJson)
        => ServedDefinitions.Parse(titleJson) is { } texts ? texts.Select(t => Str(t.Value) ?? "")
            : [WorkbenchRows.Title(titleJson, "en")];
}

/// <summary>One row per definition kind: <c>kind</c>, <c>definitions</c>, <c>published</c>, <c>parts</c> (what they hold), <c>drafts</c>, <c>versions</c>,
/// <c>payloadBytes</c> (published payloads).</summary>
public sealed class DefinitionKindsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-kinds"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var parts = (await WorkbenchRows.SectionsAsync(scope.ServiceProvider, db, ct)).All.CountBy(h => h.ContainerKind).ToDictionary();
        var stored = await db.Definitions.AsNoTracking().GroupBy(d => d.Kind)
            .Select(g => new { Kind = g.Key, Definitions = g.Count(), Published = g.Count(d => d.PublishedVersionId != null) }).ToListAsync(ct);
        var versions = await db.DefinitionVersions.AsNoTracking().GroupBy(v => v.Definition!.Kind)
            .Select(g => new { Kind = g.Key, Versions = g.Count(),
                Drafts = g.Count(v => v.Status == PEMS.Domain.Entities.Definitions.DefinitionStatus.Draft
                || v.Status == PEMS.Domain.Entities.Definitions.DefinitionStatus.Validated) }).ToListAsync(ct);
        var bytes = await db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null).GroupBy(d => d.Kind)
            .Select(g => new { Kind = g.Key, Bytes = g.Sum(d => d.PublishedVersion!.PayloadJson.Length) }).ToListAsync(ct);

        var rows = DefinitionSections.ContainerKinds.Select(k =>
        {
            var c = stored.FirstOrDefault(x => x.Kind == k); var v = versions.FirstOrDefault(x => x.Kind == k); var b = bytes.FirstOrDefault(x => x.Kind == k);
            return new Dictionary<string, object?>
            {
                ["kind"] = k, ["definitions"] = c?.Definitions ?? 0, ["published"] = c?.Published ?? 0, ["parts"] = parts.GetValueOrDefault(k),
                ["drafts"] = v?.Drafts ?? 0, ["versions"] = v?.Versions ?? 0, ["payloadBytes"] = b?.Bytes ?? 0
            };
        });
        return GridRows.Answer(rows, request.Grid);
    }
}

/// <summary>Where a definition is used: the definitions whose published version points at the kind and key of the filters <c>toKind</c> and <c>toKey</c>, or of
/// <c>ref</c> (appKey:kind:key): <c>fromKind</c>, <c>fromKey</c>, <c>role</c>.</summary>
public sealed class DefinitionUsagesGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-usages"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var toKind = WorkbenchRows.FilterValue(request, "toKind");
        var toKey = WorkbenchRows.FilterValue(request, "toKey");
        if (toKind.Length == 0 && toKey.Length == 0
            && ServedDefinitions.Plain(WorkbenchRows.FilterValue(request, "ref")).Split(':', 3) is [_, var refKind, var refKey]) (toKind, toKey) = (refKind,
            refKey);
        if (toKind.Length == 0 || toKey.Length == 0) return ([], 0);
        using var scope = scopes.CreateScope();
        var users = await scope.ServiceProvider.GetRequiredService<IDefinitionImpact>().UsedByAsync(toKind, toKey, ct);
        return GridRows.Answer(users.Select(x => new Dictionary<string, object?> { ["fromKind"] = x.Kind, ["fromKey"] = x.Key, ["role"] = x.Role,
            ["ref"] = x.Kind + ":" + x.Key }), request.Grid, "toKind", "toKey", "ref");
    }
}

/// <summary>The heaviest definitions: one row per definition with <c>ref</c>, <c>kind</c>, <c>key</c>, <c>versions</c>, <c>publishedBytes</c>,
/// <c>totalBytes</c> (every version), ordered by total size, so growth is visible where it happens.</summary>
public sealed class DefinitionLargestGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-largest"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var rows = await db.DefinitionVersions.AsNoTracking().GroupBy(v => new { v.Definition!.Kind, v.Definition.Key, v.Definition.AppKey })
            .Select(g => new { g.Key.Kind, g.Key.Key, g.Key.AppKey, Versions = g.Count(), TotalBytes = g.Sum(v => v.PayloadJson.Length) })
            .OrderByDescending(x => x.TotalBytes).ToListAsync(ct);
        return GridRows.Answer(rows.Select(x => new Dictionary<string, object?>
            { ["ref"] = $"{x.AppKey}:{x.Kind}:{x.Key}", ["kind"] = x.Kind, ["key"] = x.Key, ["versions"] = x.Versions, ["totalBytes"] = x.TotalBytes }),
            request.Grid);
    }
}

/// <summary>Growth of the definition store per month: one row per month of version creation with <c>month</c> (yyyy-MM), <c>versions</c> created and
/// <c>bytes</c> of their payloads, newest first.</summary>
public sealed class DefinitionGrowthGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-growth"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var rows = await db.DefinitionVersions.AsNoTracking().GroupBy(v => new { v.CreatedAtUtc.Year, v.CreatedAtUtc.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Versions = g.Count(), Bytes = g.Sum(v => v.PayloadJson.Length) })
            .OrderByDescending(x => x.Year).ThenByDescending(x => x.Month).ToListAsync(ct);
        return GridRows.Answer(rows.Select(x => new Dictionary<string, object?>
            { ["month"] = $"{x.Year:0000}-{x.Month:00}", ["versions"] = x.Versions, ["bytes"] = x.Bytes }), request.Grid);
    }
}

/// <summary>The health of the definition store: rows <c>metric</c>, <c>value</c>, <c>note</c>.</summary>
public sealed class DefinitionHealthGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-health"), IGridDataProvider
{
    public const int DefaultWarnMb = 1024;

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
        string Said(string key, params object?[] args) => DefaultTexts.In(EngineText(key, args), request.Culture);
        Dictionary<string, object?> Row(string metric, object? value, string note = "")
            => new() { ["metric"] = metric, ["value"] = value?.ToString() ?? "", ["note"] = note };
        List<Dictionary<string, object?>> items =
        [
            Row("retainRetiredVersions", config["Definitions:RetainRetiredVersions"] ?? Said("storeHealth.forever"), Said("storeHealth.kept")),
            Row("totalBytes", total, Said("storeHealth.everyVersion")),
            Row("warnMb", warnMb, "Definitions:StorageWarnMb"),
            Row("warning", Said(exceeded ? "engine.yes" : "engine.no"), exceeded ? Said("storeHealth.above", warnMb) : ""),
            Row("cacheHits", hits, Said("storeHealth.sinceStart")),
            Row("cacheMisses", misses, rate),
            Row("stampReads", PEMS.Persistence.Services.DefinitionCacheStats.StampReads),
            Row("evictions", PEMS.Persistence.Services.DefinitionCacheStats.Evictions, Said("storeHealth.publishesSeen")),
        ];
        return GridRows.Answer(items, request.Grid);
    }
}
