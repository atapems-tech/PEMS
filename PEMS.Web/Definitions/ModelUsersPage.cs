using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the page on which the users see the records of a model, for the link after a publish: the one its list names, its list in the menu or its first one, the
/// page under its own key, or the page of the menu whose first list reads the model (of several the one named after the model). Null when there is none: a
/// wrong address is worse than no link.
/// </summary>
public static partial class ModelUsersPage
{
    [GeneratedRegex(@"""url""\s*:\s*""/d/([a-z0-9.-]+)|""def:([a-z0-9.-]+)""")]
    private static partial Regex Lists();

    public static async Task<string?> FindAsync(IDefinitionStore store, IDefinitionImpact? impact, string key, JsonObject model, CancellationToken ct)
    {
        if (OwnList(model) is { } own) return own;
        if (await store.GetPublishedAsync("page", key, "core", ct) is not null) return "/p/" + key;
        if (impact is null) return null;
        var sources = (await store.ListPublishedAsync("data-source", "core", ct)).Where(s => Reads(s.PayloadJson, key)).Select(s => s.Key)
            .ToHashSet(StringComparer.Ordinal);
        if (sources.Count == 0) return null;
        // the lists that stand in pages
        var tables = (await store.ListPublishedAsync("component", "core", ct))
            .ToDictionary(d => d.Key, d => FirstList(d.PayloadJson, null), StringComparer.Ordinal);
        var pages = (await store.ListPublishedAsync("page", "core", ct)).Where(p => FirstList(p.PayloadJson, tables) is { } list && sources.Contains(list))
            .Select(p => p.Key);
        foreach (var page in InOrder(pages, key))
            if ((await impact.UsedByAsync("page", page, ct)).Any(u => u.Role == "menu-link")) return "/p/" + page;
        return null;
    }

    /// <summary>The source of the first list of a page, written in it or in a table of a model it shows (<c>def:&lt;key&gt;</c>).</summary>
    private static string? FirstList(string payload, Dictionary<string, string?>? tables)
        => Lists().Matches(payload).Select(m => m.Groups[1].Success ? m.Groups[1].Value : tables?.GetValueOrDefault(m.Groups[2].Value))
            .FirstOrDefault(s => s is not null);

    /// <summary>The page the list of the model names, or its main list; null for a model without a list of its own.</summary>
    public static string? OwnList(JsonObject model)
        => model["list"] is not JsonObject lists ? null : Str(lists["page"])
            ?? (Main(model, lists.Where(l => l.Value is JsonObject && !ModelSections.IsTable(l.Value)).Select(l => l.Key)) is { } main ? "/p/" + main : null);

    /// <summary>Of several lists of a model the one its place in the menu opens, else the first; null when there is none.</summary>
    public static string? Main(JsonObject model, IEnumerable<string> lists)
    {
        var known = lists.ToList();
        var places = model["menu"]?["links"] is JsonArray links ? links.OfType<JsonObject>() : model["menu"] is JsonObject place ? [place] : [];
        return places.Select(p => Str(p["page"])).FirstOrDefault(p => p is not null && known.Contains(p)) ?? known.FirstOrDefault();
    }

    /// <summary>The pages with the name of the model in their key first, then the shorter key. Pure.</summary>
    public static IEnumerable<string> InOrder(IEnumerable<string> pages, string key)
        => pages.OrderByDescending(p => p.Contains(key[(key.IndexOf('.') + 1)..], StringComparison.Ordinal)).ThenBy(p => p.Length)
            .ThenBy(p => p, StringComparer.Ordinal);

    private static bool Reads(string payload, string key)
    {
        if (!payload.Contains(key, StringComparison.Ordinal)) return false;
        try { return JsonNode.Parse(payload)?["parameters"] is JsonObject parameters && Str(parameters["recordType"]) == key; }
        catch (JsonException) { return false; }
    }
}
