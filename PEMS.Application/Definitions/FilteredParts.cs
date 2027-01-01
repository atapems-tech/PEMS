using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>A part that says <c>"filtered": true</c> shows what the filters of its page ask: every address of rows (<c>/d/key</c>) in it asks <c>f.{name}</c>
/// for each filter, with the value of the page. The link of an export follows too; a document (<c>/x/key</c>) takes the plain name.</summary>
public static class FilteredParts
{
    public const string Filtered = "filtered";
    private const string Filters = "filters", PageFilters = "page-filters", Rows = "/d/", Download = "/x/";
    private static readonly string[] Exports = [Download, "/a/"];

    /// <summary>The regions with the filters in the addresses; the regions themselves when no part follows them.</summary>
    public static JsonNode Whole(JsonNode regions)
    {
        if (!Parts(regions).Any(p => p.ContainsKey(Filtered))) return regions;
        var whole = regions.DeepClone();
        var every = Names(whole);
        foreach (var part in Parts(whole).Where(p => p.ContainsKey(Filtered)).ToList())
            Follow(part, every);
        return whole;
    }

    /// <summary>The sections with the filters in the addresses of the list pages that follow them (<c>args</c> beside <c>parts</c>).</summary>
    public static JsonObject WholeLists(JsonObject payload)
    {
        if (!Lists(payload).Any()) return payload;
        var whole = (JsonObject)payload.DeepClone();
        foreach (var list in Lists(whole).ToList()) Follow((JsonObject)list["args"]!, Names(list["parts"]));
        return whole;
    }

    private static IEnumerable<JsonObject> Lists(JsonNode? node)
        => node is JsonObject o ? o.SelectMany(p => Lists(p.Value)).Concat(IsSaid((o["args"] as JsonObject)?[Filtered]) ? [o] : [])
            : node is JsonArray list ? list.SelectMany(Lists) : [];

    private static List<string> Names(JsonNode? regions)
        => Parts(regions).SelectMany(Fields).Select(f => f is JsonObject o ? Word(o["name"]) : Word(f)).OfType<string>().Distinct().ToList();

    private static void Follow(JsonObject part, List<string> every)
    {
        if (!IsSaid(part[Filtered])) throw new FormatException("filtered is true, or a list of filters of the page.");
        var names = part[Filtered] is JsonArray some ? some.Select(Word).OfType<string>().ToList() : (bool)part[Filtered]! ? every : [];
        part.Remove(Filtered);
        Ask(part, names);
    }

    private static bool IsSaid(JsonNode? node) => node is JsonArray || IsYesNo(node);

    /// <summary>The parts of all regions of a page.</summary>
    internal static IEnumerable<JsonObject> Parts(JsonNode? regions)
        => (regions as JsonObject ?? new JsonObject()).Select(r => r.Value).OfType<JsonArray>().SelectMany(r => r).OfType<JsonObject>();

    private static IEnumerable<JsonNode?> Fields(JsonObject part)
        => part[Filters] as JsonArray ?? (Word(part["component"]) == PageFilters ? (part["inputs"] as JsonObject)?["fields"] as JsonArray : null) ?? [];

    private static void Ask(JsonNode? node, List<string> names)
    {
        if (node is JsonObject o)
            foreach (var (key, value) in o.ToList())
                if (Address(value, key) is { } address) o[key] = With(address, names);
                else Ask(value, names);
        else if (node is JsonArray list)
            for (var i = 0; i < list.Count; i++)
                if (Address(list[i]) is { } address) list[i] = With(address, names);
                else Ask(list[i], names);
    }

    private static string? Address(JsonNode? node, string? key = null)
        => Word(node) is { } text && (text.StartsWith(Rows, StringComparison.Ordinal) || key is "exportUrl" or "asked"
            || key == "href" && Exports.Any(e => text.StartsWith(e, StringComparison.Ordinal))) ? text : null;

    private static string With(string address, List<string> names)
    {
        var before = address.StartsWith(Download, StringComparison.Ordinal) ? "" : "f.";
        foreach (var name in names.Where(n => !address.Contains($"?{before}{n}=", StringComparison.Ordinal)
            && !address.Contains($"&{before}{n}=", StringComparison.Ordinal)))
            address += $"{(address.EndsWith('?') ? "" : address.Contains('?', StringComparison.Ordinal) ? "&" : "?")}{before}{name}={{{{params.{name}|url}}}}";
        return address;
    }
}
