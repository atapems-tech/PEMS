using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// the definition workbench reads definitions as grid rows, so its list, details, usage and storage pages are stored pages over these data sources (entity-list,
// record-view, entity-chart): nothing about the workbench is a compiled screen. Each data source definition names a permission (Definitions.View); the
// providers only shape rows.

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

    /// <summary>The index of the stored containers (<see cref="DefinitionSectionIndex"/>): the store's cached one, else one built from the database.</summary>
    public static async Task<DefinitionSectionIndex> SectionsAsync(IServiceProvider services, PEMSDbContext db, CancellationToken ct)
        => services.GetService<PEMS.Persistence.Services.DefinitionStore>() is { } store ? await store.SectionsAsync(ct)
            : await PEMS.Persistence.Services.DefinitionStore.BuildSectionsAsync(db, ct);
}

/// <summary>The definitions of the store as rows: <c>ref</c> (appKey:kind:key, the id of a row), key, kind, appKey, title, origin, publishedVersion, hasDraft,
/// isCustomized, revision, createdAt. Filters kind, appKey and ref; the search matches key and title.</summary>
/// <remarks>
/// a definition a stored container holds is a row under its old kind and key, with the version, the draft and the revision of its container; its archived old
/// row (an upgraded database) is not a second one. It is customized when it differs from the shipped one itself, not when another part of its container does.
/// </remarks>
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
        var members = index.All.Where(h => !h.SameRow && (kind.Length == 0 || h.Definition.Kind == kind)
            && (appKey.Length == 0 || h.Definition.AppKey == appKey)).ToList();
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
                if (search.Length == 0 || d.Key.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || Titles(served.Summary.TitleJson).Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase)))
                    found[(d.AppKey, d.Kind, d.Key)] = served;
            }
        }
        var matching = found.Where(f => reference.Length == 0 || $"{f.Key.AppKey}:{f.Key.Kind}:{f.Key.Key}" == reference)
            .OrderBy(f => f.Key.Kind, StringComparer.Ordinal).ThenBy(f => f.Key.Key, StringComparer.Ordinal).ThenBy(f => f.Key.AppKey, StringComparer.Ordinal)
                .Select(f => f.Value).ToList();

        var rows = new List<object>();
        foreach (var served in matching.Skip((Math.Max(1, request.Grid.Page) - 1) * request.Grid.PageSize).Take(request.Grid.PageSize))
        {
            var d = served.Summary;
            var customized = d.IsCustomized
                && (!served.IsMember || await definitions.GetHeldUpstreamAsync(served.Held!, ct) is not { Success: true } own || own.Value!.Customized);
            rows.Add(new Dictionary<string, object?>
            {
                ["ref"] = $"{d.AppKey}:{d.Kind}:{d.Key}", ["key"] = d.Key, ["kind"] = d.Kind, ["appKey"] = d.AppKey,
                    ["title"] = WorkbenchRows.Title(d.TitleJson, request.Culture),
                ["origin"] = d.Origin.ToString(), ["publishedVersion"] = d.PublishedVersion, ["hasDraft"] = d.HasDraft, ["isCustomized"] = customized,
                    ["revision"] = d.Revision,
                ["createdAt"] = d.CreatedAtUtc.ToString("s", System.Globalization.CultureInfo.InvariantCulture)
            });
        }
        return (rows, matching.Count);
    }

    /// <summary>The texts of a title in every language it has (a title inside a container may be stored with escapes, so its JSON cannot be
    /// searched).</summary>
    private static IEnumerable<string> Titles(string titleJson)
        => ServedDefinitions.Parse(titleJson) is { } texts ? texts.Select(t => t.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : "")
            : [WorkbenchRows.Title(titleJson, "en")];
}

/// <summary>
/// One row per registered definition kind: <c>kind</c>, <c>owner</c> (where the kind lives), <c>definitions</c>, <c>published</c>, <c>drafts</c>,
/// <c>versions</c>, <c>payloadBytes</c> (published payloads). The list of kinds, their counts and their size on disk are one data source: the kind catalog and
/// the storage report.
/// </summary>
public sealed class DefinitionKindsGridProvider(IServiceScopeFactory scopes, DefinitionOwnership ownership) : DefinitionHandler("definition-kinds"),
    IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var kinds = scope.ServiceProvider.GetServices<IDefinitionKind>();
        // counted as the definitions are served: an old definition a stored container gives counts under its old kind (its own row is archived), and a
        // container as a row of its kind (model, flow, screen, module); one (appKey, key) counts once
        var names = kinds.Select(k => k.Key).Concat(DefinitionSections.ContainerKinds).Distinct(StringComparer.Ordinal).ToList();
        var index = await WorkbenchRows.SectionsAsync(scope.ServiceProvider, db, ct);
        var served = await PEMS.Persistence.Services.DefinitionStore.PublishedOfKindsAsync(db, index, names, ct);
        var stored = await db.Definitions.AsNoTracking().Select(d => new { d.Kind, d.AppKey, d.Key, Published = d.PublishedVersionId != null }).ToListAsync(ct);
        var perKind = names.Select(k => new
        {
            Kind = k,
            Definitions = stored.Where(d => d.Kind == k).Select(d => (d.AppKey, d.Key))
                .Concat(index.All.Where(h => h.Definition.Kind == k).Select(h => (h.Definition.AppKey, h.Definition.Key))).Distinct().Count(),
            Published = served.Where(d => d.Kind == k).Select(d => (d.AppKey, d.Key))
                .Concat(stored.Where(d => d.Kind == k && d.Published && index.IsContainer(k, d.Key, d.AppKey)).Select(d => (d.AppKey, d.Key))).Distinct()
                    .Count(),
        }).ToList();
        var versions = await db.DefinitionVersions.AsNoTracking().GroupBy(v => v.Definition!.Kind)
            .Select(g => new { Kind = g.Key, Versions = g.Count(),
                Drafts = g.Count(v => v.Status == PEMS.Domain.Entities.Definitions.DefinitionStatus.Draft
                || v.Status == PEMS.Domain.Entities.Definitions.DefinitionStatus.Validated) }).ToListAsync(ct);
        var bytes = await db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null).GroupBy(d => d.Kind)
            .Select(g => new { Kind = g.Key, Bytes = g.Sum(d => d.PublishedVersion!.PayloadJson.Length) }).ToListAsync(ct);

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

/// <summary>Where a definition is used: the definitions whose published version points at the kind and key of the filters <c>toKind</c> and <c>toKey</c>, or of
/// <c>ref</c> (appKey:kind:key): <c>fromKind</c>, <c>fromKey</c>, <c>role</c>.</summary>
/// <remarks>asked of <see cref="IDefinitionImpact.UsedByAsync"/>, which names the definition inside a container that points there, not the container.</remarks>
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
        var page = Math.Max(1, request.Grid.Page);
        return (users.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize)
            .Select(x => (object)new Dictionary<string, object?> { ["fromKind"] = x.Kind, ["fromKey"] = x.Key, ["role"] = x.Role,
                ["ref"] = x.Kind + ":" + x.Key }).ToList(), users.Count);
    }
}

/// <summary>
/// The heaviest definitions: one row per definition with <c>ref</c>, <c>kind</c>, <c>key</c>, <c>versions</c>, <c>publishedBytes</c>, <c>totalBytes</c> (every
/// version), ordered by total size, so growth is visible where it happens. Versions are kept forever; nothing here deletes.
/// </summary>
public sealed class DefinitionLargestGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-largest"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var rows = await db.DefinitionVersions.AsNoTracking().GroupBy(v => new { v.Definition!.Kind, v.Definition.Key, v.Definition.AppKey })
            .Select(g => new { g.Key.Kind, g.Key.Key, g.Key.AppKey, Versions = g.Count(), TotalBytes = g.Sum(v => v.PayloadJson.Length) })
            .OrderByDescending(x => x.TotalBytes).Take(Math.Max(1, request.Grid.PageSize)).ToListAsync(ct);
        IReadOnlyList<object> items = rows.Select(x => (object)new Dictionary<string, object?>
            { ["ref"] = $"{x.AppKey}:{x.Kind}:{x.Key}", ["kind"] = x.Kind, ["key"] = x.Key, ["versions"] = x.Versions, ["totalBytes"] = x.TotalBytes })
                .ToList();
        return (items, items.Count);
    }
}

/// <summary>
/// Growth of the definition store per month: one row per month of version creation with <c>month</c> (yyyy-MM), <c>versions</c> created and <c>bytes</c> of
/// their payloads, newest first. Read only; nothing here deletes.
/// </summary>
public sealed class DefinitionGrowthGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-growth"), IGridDataProvider
{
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
/// The health of the definition store: rows <c>metric</c>, <c>value</c>, <c>note</c>: the policy (<c>Definitions:RetainRetiredVersions</c>, only
/// <c>forever</c>), the total size of every version, the warning size (<c>Definitions:StorageWarnMb</c>, default 1024) and whether it is exceeded, and the
/// cache counters of this process (hits, misses, stamp reads, evictions).
/// </summary>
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
        object Row(string metric, object? value, string note = "")
            => new Dictionary<string, object?> { ["metric"] = metric, ["value"] = value?.ToString() ?? "", ["note"] = note };
        IReadOnlyList<object> items =
        [
            Row("retainRetiredVersions", config["Definitions:RetainRetiredVersions"]
                ?? "forever", "retired versions are kept forever; nothing deletes a version"),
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
