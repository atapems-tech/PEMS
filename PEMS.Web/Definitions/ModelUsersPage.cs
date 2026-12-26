using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1420: the page on which the users see the records of a model, for the link after a publish: the one its list names, its first list, the page under its own key, or the page of the menu whose
/// first list reads the model (of several the one named after the model). Null when there is none: a wrong address is worse than no link.
/// </summary>
public static partial class ModelUsersPage
{
    [GeneratedRegex(@"""url""\s*:\s*""/d/([a-z0-9.-]+)")]
    private static partial Regex FirstList();

    public static async Task<string?> FindAsync(IDefinitionStore store, IDefinitionImpact? impact, string key, JsonObject model, CancellationToken ct)
    {
        if (OwnList(model) is { } own) return own;
        if (await store.GetPublishedAsync("page", key, "core", ct) is not null) return "/p/" + key;
        if (impact is null) return null;
        var sources = (await store.ListPublishedAsync("data-source", "core", ct)).Where(s => Reads(s.PayloadJson, key)).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        if (sources.Count == 0) return null;
        var pages = (await store.ListPublishedAsync("page", "core", ct)).Where(p => FirstList().Match(p.PayloadJson) is { Success: true } list && sources.Contains(list.Groups[1].Value)).Select(p => p.Key);
        foreach (var page in InOrder(pages, key))
            if ((await impact.UsedByAsync("page", page, ct)).Any(u => u.Role == "menu-link")) return "/p/" + page;
        return null;
    }

    /// <summary>The page the list of the model names, or its first list; null for a model without a list of its own.</summary>
    public static string? OwnList(JsonObject model)
        => model["list"] is not JsonObject lists ? null
            : KindChecks.Str(lists["page"]) ?? (lists.FirstOrDefault(l => l.Value is JsonObject).Key is { } first ? "/p/" + first : null);

    /// <summary>The pages with the name of the model in their key first, then the shorter key. Pure.</summary>
    public static IEnumerable<string> InOrder(IEnumerable<string> pages, string key)
        => pages.OrderByDescending(p => p.Contains(key[(key.IndexOf('.') + 1)..], StringComparison.Ordinal)).ThenBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal);

    private static bool Reads(string payload, string key)
    {
        if (!payload.Contains(key, StringComparison.Ordinal)) return false;
        try { return JsonNode.Parse(payload)?["parameters"] is JsonObject parameters && KindChecks.Str(parameters["recordType"]) == key; }
        catch (JsonException) { return false; }
    }
}
