using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>The values of a row that the addresses of a list name (<c>{field}</c> in the link of a column or in a button) against the source of its rows. A
/// value the source does not give is empty, so the link or button would open without its record.</summary>
public static partial class RowAddresses
{
    private const string Columns = "columns", Rows = "/d/";

    /// <summary>The names no source gives, of the lists of a container whose rows stand in it too.</summary>
    public static IReadOnlyList<DefinitionFieldError> Problems(IReadOnlyList<SectionedDefinition> held)
    {
        var sources = held.Where(d => d.Kind == "data-source").GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.First().PayloadJson);
        var found = new List<DefinitionFieldError>();
        if (sources.Count == 0) return found;
        var given = new Dictionary<string, HashSet<string>?>(StringComparer.Ordinal);
        foreach (var page in held.Where(d => d.Kind != "data-source" && d.PayloadJson.Contains($"\"{Columns}\"", StringComparison.Ordinal)))
            foreach (var (list, at) in StepNames.Holders(JsonNode.Parse(page.PayloadJson), "", Columns))
            {
                if (Str(list["url"]) is not { } url || !url.StartsWith(Rows, StringComparison.Ordinal)) continue;
                var source = url[Rows.Length..].Split('?', '$', '/')[0];
                if (!given.TryGetValue(source, out var names)) given[source] = names = Given(sources, source, []);
                if (names is null) continue;
                found.AddRange(Named(list[Columns] as JsonArray).Where(n => !names.Contains(n.Name)).Select(n => DefinitionFieldError.Told(
                    page.At($"{at}/{Columns}/{n.At}"), "unread-name", "Def_Err_UnknownField", InBoth("list.unreadName", source, n.Name))));
            }
        return found;
    }

    /// <summary>The names in the addresses of a list, each with its place among the columns.</summary>
    private static IEnumerable<(string At, string Name)> Named(JsonArray? columns)
    {
        foreach (var (column, i) in (columns ?? []).Select((c, i) => (c as JsonObject, i)))
        {
            foreach (var name in In(column?["href"]).Where(n => n != "value")) yield return ($"{i}/href", name);
            foreach (var (action, k) in (column?["actions"] as JsonArray ?? []).Select((a, k) => (a as JsonObject, k)))
            {
                foreach (var name in In(action?["url"])) yield return ($"{i}/actions/{k}/url", name);
                foreach (var (field, value) in action?["values"] as JsonObject ?? [])
                    foreach (var name in In(value)) yield return ($"{i}/actions/{k}/values/{field}", name);
            }
        }
    }

    private static IEnumerable<string> In(JsonNode? address) => Place().Matches(Str(address) ?? "").Select(m => m.Groups[1].Value);

    [GeneratedRegex(@"(?<!\{)\{(?:raw\.)?([A-Za-z_][A-Za-z0-9_]*)\}(?!\})")]
    private static partial Regex Place();

    /// <summary>The names a source and the source it goes on from write; null when one of them stands elsewhere or gets its columns from a class.</summary>
    private static HashSet<string>? Given(Dictionary<string, string> sources, string key, HashSet<string> open)
    {
        if (!open.Add(key) || !sources.TryGetValue(key, out var json) || JsonNode.Parse(json) is not JsonObject source) return null;
        var (provider, parameters) = (Str(source["provider"]) ?? "", source["parameters"]);
        var goesOn = provider == "rows-pipeline";
        if (!goesOn && !provider.StartsWith("record", StringComparison.Ordinal)) return null;
        var names = Words(parameters).Append("id").ToHashSet(StringComparer.Ordinal);
        if (!goesOn) return names;
        if (Str(parameters?["source"]) is not { } from || Given(sources, from, open) is not { } before) return null;
        names.UnionWith(before);
        return names;
    }

    // every word a source writes; a column it hides is not sent
    private static IEnumerable<string> Words(JsonNode? node) => node switch
    {
        JsonObject o when On(o["hidden"]) => [],
        JsonObject o => o.SelectMany(p => Words(p.Value).Prepend(p.Key)),
        JsonArray list => list.SelectMany(Words),
        JsonValue v when Str(v) is { } text => [text],
        _ => [],
    };
}
