using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using DefinitionStatus = PEMS.Domain.Entities.Definitions.DefinitionStatus;

namespace PEMS.Web.Definitions;

// The version history of a definition, the difference between two versions and the verdict of publishing a retired version again are rows of data sources, so
// the history page is a stored page over them (no compiled screen).

/// <summary>One difference between two payloads: a JSON Pointer, what happened (<c>added</c>, <c>removed</c>, <c>changed</c>) and both values as
/// text.</summary>
public sealed record PayloadDifference(string Pointer, string Change, string? From, string? To);

/// <summary>The JSON-aware difference of two payloads: objects are compared by property and arrays by position, so a text in fa or en shows as its own pointer.
/// Pure.</summary>
public static class PayloadDiff
{
    public static IReadOnlyList<PayloadDifference> Compare(string fromJson, string toJson)
    {
        var rows = new List<PayloadDifference>();
        Walk(Parse(fromJson), Parse(toJson), "", rows);
        return rows;
    }

    private static JsonNode? Parse(string json) { try { return JsonNode.Parse(json); } catch (JsonException) { return null; } }

    private static string Show(JsonNode? node) => AsText(node) ?? "";

    private static void Walk(JsonNode? from, JsonNode? to, string pointer, List<PayloadDifference> rows)
    {
        switch (from, to)
        {
            case (JsonObject fo, JsonObject to2):
                foreach (var key in fo.Select(p => p.Key).Concat(to2.Select(p => p.Key)).Distinct(StringComparer.Ordinal))
                    Walk(fo.TryGetPropertyValue(key, out var a) ? a : null, to2.TryGetPropertyValue(key, out var b) ? b
                        : null, pointer + "/" + key.Replace("~", "~0").Replace("/", "~1"), rows);
                break;
            case (JsonArray fa, JsonArray ta):
                for (var i = 0; i < Math.Max(fa.Count, ta.Count); i++) Walk(i < fa.Count ? fa[i] : null, i < ta.Count ? ta[i] : null, pointer + "/" + i, rows);
                break;
            default:
                if (from is null && to is null) return;
                if (from is null) rows.Add(new PayloadDifference(pointer, "added", null, Show(to)));
                else if (to is null) rows.Add(new PayloadDifference(pointer, "removed", Show(from), null));
                else if (!JsonNode.DeepEquals(from, to)) rows.Add(new PayloadDifference(pointer, "changed", Show(from), Show(to)));
                break;
        }
    }
}

internal static class HistoryRows
{
    /// <summary>The id of the definition of <c>appKey:kind:key</c>, or null.</summary>
    public static async Task<int?> FindAsync(IDefinitionService definitions, string reference, CancellationToken ct)
    {
        var parts = ServedDefinitions.Plain(reference).Split(':', 3);   // the stored view of the editor keeps its mark in the reference
        return parts.Length == 3 ? (await definitions.FindAsync(parts[0], parts[1], parts[2], ct))?.Id : null;
    }

    /// <summary>The document of a served definition in one version of its row; null when there is none.</summary>
    public static async Task<string?> DocumentAsync(IDefinitionService definitions, ServedDefinition served, int version, CancellationToken ct)
    {
        var found = served.IsMember ? await definitions.GetHeldVersionAsync(served.Held!, version, ct)
            : await definitions.GetVersionAsync(served.Row.Id, version, ct);
        return found.Success ? found.Value!.PayloadJson : null;
    }
}

/// <summary>The versions of one definition (filter <c>ref</c> = <c>appKey:kind:key</c>), newest first.</summary>
public sealed class DefinitionVersionsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-versions"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        if (reference.Length == 0) return ([], 0);
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        var impact = scope.ServiceProvider.GetRequiredService<IDefinitionImpact>();
        if (await ServedDefinitions.FindAsync(definitions, reference, drafts: false, ct) is not { } served) return ([], 0);
        if (await VersionsAsync(definitions, served, ct) is not (var versions, var published)) return ([], 0);

        var (page, total) = GridRows.Answer(versions.OrderByDescending(v => v.Number).Select(v => new Dictionary<string, object?>
            {
                ["versionRef"] = reference + ":" + v.Number, ["ref"] = reference, ["number"] = v.Number, ["status"] = v.Status.ToString(),
                ["hash"] = v.ContentHash.Length > 12 ? v.ContentHash[..12] : v.ContentHash, ["summary"] = v.ChangeSummary ?? "",
                ["previewUrl"] = $"{DefinitionEditorLinks.Preview(reference)}&version={v.Number}", ["createdAt"] = Time(v.CreatedAtUtc),
                ["publishedAt"] = Time(v.PublishedAtUtc), ["publishedBy"] = v.PublishedBy ?? "", ["retiredAt"] = Time(v.RetiredAtUtc),
            }), request.Grid, "ref");
        // only the versions of the page are checked
        var shown = page.Cast<Dictionary<string, object?>>().ToDictionary(row => (int)row["number"]!);
        var reports = await ReportsAsync(impact, served, versions.Where(v => shown.ContainsKey(v.Number)).ToList(), published, ct);
        foreach (var (number, row) in shown)
        {
            var report = reports.GetValueOrDefault(number);
            (row["verdict"], row["reason"]) = (report?.Verdict ?? "", (request.Culture == "fa" ? report?.TextFa() : report?.Text()) ?? "");
        }
        return (page, total);
    }

    private static string Time(DateTime? at) => at is { } utc ? Clock.Local(utc).ToString("s", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>The versions of a definition and the number of the published one; null when the definition is gone.</summary>
    private static async Task<(IReadOnlyList<DefinitionVersionInfo> Versions, int? Published)?> VersionsAsync(IDefinitionService definitions,
        ServedDefinition served, CancellationToken ct)
    {
        if (served.IsMember)
        {
            var held = (await definitions.GetHeldVersionsAsync(served.Held!, ct)).Select(v => v.Info).ToList();
            return (held, held.FirstOrDefault(v => v.Status == DefinitionStatus.Published)?.Number);
        }
        var detail = await definitions.GetAsync(served.Row.Id, ct);
        return detail.Success ? (detail.Value!.Versions, detail.Value.Summary.PublishedVersion) : null;
    }

    /// <summary>What would happen if a version were published, by its number: a draft for the first time, an earlier one again. Nothing for the version in
    /// use.</summary>
    private static async Task<Dictionary<int, ImpactReport>> ReportsAsync(IDefinitionImpact impact, ServedDefinition served,
        IReadOnlyList<DefinitionVersionInfo> versions, int? published, CancellationToken ct)
    {
        var earlier = versions.Where(v => v.Status is DefinitionStatus.Retired or DefinitionStatus.Published && v.Number != published).Select(v => v.Number);
        var reports = new Dictionary<int, ImpactReport>(await impact.PrecheckRollbacksAsync(served.Row.Id, served.IsMember ? served.Held : null,
            earlier.ToList(), ct));
        foreach (var draft in versions.Where(v => v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated))
            reports[draft.Number] = await impact.PrecheckPublishAsync(served.Row.Id, ct);
        return reports;
    }
}

/// <summary>The difference between two versions (filters <c>ref</c>, <c>from</c> and <c>to</c>, the version numbers): <c>pointer</c>, <c>change</c> (added,
/// removed, changed), <c>from</c> and <c>to</c> as text, in the order of the payload.</summary>
public sealed class DefinitionDiffGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-diff"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        if (reference.Length == 0 || !int.TryParse(WorkbenchRows.FilterValue(request, "from"), out var from)
            || !int.TryParse(WorkbenchRows.FilterValue(request, "to"), out var to)) return ([], 0);
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        if (await ServedDefinitions.FindAsync(definitions, reference, drafts: false, ct) is not { } served) return ([], 0);
        if (await HistoryRows.DocumentAsync(definitions, served, from, ct) is not { } a
            || await HistoryRows.DocumentAsync(definitions, served, to, ct) is not { } b) return ([], 0);
        var rows = PayloadDiff.Compare(a, b);
        return GridRows.Answer(rows.Select(r => new Dictionary<string, object?> { ["pointer"] = r.Pointer, ["change"] = r.Change, ["from"] = r.From ?? "",
            ["to"] = r.To ?? "" }), request.Grid, "ref", "from", "to");
    }
}

/// <summary>The packages run on this installation, newest first: <c>id</c>, <c>kind</c>, <c>version</c>, <c>result</c> (applied or failed), <c>summary</c>,
/// <c>backup</c>, <c>by</c>, <c>at</c>, <c>hash</c> (first 12 characters).</summary>
public sealed class MigratorHistoryGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("migrator-history"), IGridDataProvider
{
    public override IReadOnlyCollection<string>? AllowedRoles => ["SystemAdmin"];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMS.Persistence.Context.PEMSDbContext>();
        var rows = await db.AppliedPackages.AsNoTracking().OrderByDescending(p => p.AppliedAtUtc).ToListAsync(ct);   // short rows, one for each package run
        return GridRows.Answer(rows.Select(p => new Dictionary<string, object?>
        {
            ["id"] = p.AppliedPackageId, ["kind"] = p.Kind, ["version"] = p.Version ?? "", ["result"] = p.Succeeded ? "applied"
                : "failed", ["summary"] = p.Summary ?? "", ["backup"] = p.BackupPoint ?? "",
            ["by"] = p.AppliedBy ?? "", ["at"] = p.AppliedAtUtc.ToString("s", System.Globalization.CultureInfo.InvariantCulture),
                ["hash"] = p.PackageHash.Length > 12 ? p.PackageHash[..12] : p.PackageHash,
        }), request.Grid);
    }
}
