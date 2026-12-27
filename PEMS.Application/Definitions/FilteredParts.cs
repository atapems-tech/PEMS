using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>
/// A part that says <c>"filtered": true</c> shows what the filters of its page ask: every address of rows (<c>/d/key</c>) in it asks <c>f.{name}</c> for each filter, with the value of the page.
/// A list names the filters it follows; a filter the address asks already stays as it is written. tools/unify/filtered_parts.py holds the same rule.
/// </summary>
public static class FilteredParts
{
    public const string Filtered = "filtered";
    private const string Filters = "filters", PageFilters = "page-filters", Rows = "/d/";

    /// <summary>The regions with the filters in the addresses; the regions themselves when no part follows them.</summary>
    public static JsonNode Whole(JsonNode regions)
    {
        if (!Parts(regions).Any(p => p.ContainsKey(Filtered))) return regions;
        var whole = regions.DeepClone();
        var every = Parts(whole).SelectMany(Fields).Select(f => f is JsonObject o ? Lines.Str(o["name"]) : Lines.Str(f)).OfType<string>().Distinct().ToList();
        foreach (var part in Parts(whole).Where(p => p.ContainsKey(Filtered)))
        {
            var names = part[Filtered] switch
            {
                JsonArray some => some.Select(Lines.Str).OfType<string>().ToList(),
                JsonValue said when said.TryGetValue<bool>(out var follows) => follows ? every : [],
                _ => throw new FormatException("filtered is true, or a list of filters of the page."),
            };
            part.Remove(Filtered);
            Ask(part, names);
        }
        return whole;
    }

    private static IEnumerable<JsonObject> Parts(JsonNode? regions)
        => (regions as JsonObject ?? new JsonObject()).Select(r => r.Value).OfType<JsonArray>().SelectMany(r => r).OfType<JsonObject>();

    private static IEnumerable<JsonNode?> Fields(JsonObject part)
        => part[Filters] as JsonArray ?? (Lines.Str(part["component"]) == PageFilters ? (part["inputs"] as JsonObject)?["fields"] as JsonArray : null) ?? [];

    private static void Ask(JsonNode? node, List<string> names)
    {
        if (node is JsonObject o)
            foreach (var (key, value) in o.ToList())
                if (Address(value) is { } address) o[key] = With(address, names);
                else Ask(value, names);
        else if (node is JsonArray list)
            for (var i = 0; i < list.Count; i++)
                if (Address(list[i]) is { } address) list[i] = With(address, names);
                else Ask(list[i], names);
    }

    private static string? Address(JsonNode? node) => Lines.Str(node) is { } text && text.StartsWith(Rows, StringComparison.Ordinal) ? text : null;

    private static string With(string address, List<string> names)
    {
        foreach (var name in names.Where(n => !address.Contains($"?f.{n}=", StringComparison.Ordinal) && !address.Contains($"&f.{n}=", StringComparison.Ordinal)))
            address += $"{(address.Contains('?', StringComparison.Ordinal) ? '&' : '?')}f.{name}={{{{params.{name}|url}}}}";
        return address;
    }
}
