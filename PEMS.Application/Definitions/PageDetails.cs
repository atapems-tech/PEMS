using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1241: a list page may hold its details page as a block, <c>"details": { "title": {...}, "description": {...}, "payload": { a page payload } }</c>.
/// The page <c>{key}-details</c> is then served from that block of page <c>{key}</c> when no page <c>{key}-details</c> is stored; a stored one always wins,
/// so a definition kept in the database (system or customised) is used as before. The address <c>/p/{key}-details</c>, the route rule and the grants of the
/// key <c>{key}-details</c> stay the same.
/// </summary>
public static class PageDetails
{
    public const string Property = "details";
    public const string Suffix = "-details";

    /// <summary>The list page that may hold the details page <paramref name="key"/>: <c>x-details</c> gives <c>x</c>.</summary>
    public static bool TryListKey(string key, out string listKey)
    {
        listKey = key.Length > Suffix.Length && key.EndsWith(Suffix, StringComparison.Ordinal) ? key[..^Suffix.Length] : "";
        return listKey.Length > 0;
    }

    /// <summary>The block of a page payload, or null when it holds none.</summary>
    public static JsonObject? BlockOf(string payloadJson)
    {
        if (!payloadJson.Contains("\"" + Property + "\"", StringComparison.Ordinal)) return null;   // most pages have none: no parse
        try { return JsonNode.Parse(payloadJson) is JsonObject o && o[Property] is JsonObject block && block["payload"] is JsonObject ? block : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The details page held by the list page <paramref name="list"/>, or null when it holds none.</summary>
    public static PublishedDefinition? Derive(PublishedDefinition list)
    {
        if (list.Kind != "page" || BlockOf(list.PayloadJson) is not { } block) return null;
        return new PublishedDefinition("page", list.Key + Suffix, list.AppKey, list.VersionNumber,
            block["payload"]!.ToJsonString(), list.ContentHash + Property, block["title"]?.ToJsonString()) { Module = list.Module };
    }

    /// <summary>The list with the details pages its list pages hold, unless a page of that key is in the list already.</summary>
    public static IReadOnlyList<PublishedDefinition> WithDerived(IReadOnlyList<PublishedDefinition> pages)
    {
        List<PublishedDefinition>? added = null;
        HashSet<string>? keys = null;
        foreach (var p in pages)
        {
            if (Derive(p) is not { } d) continue;
            keys ??= pages.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
            if (!keys.Add(d.Key)) continue;
            (added ??= []).Add(d);
        }
        return added is null ? pages : [.. pages, .. added];
    }
}
