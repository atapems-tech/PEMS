using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a part of a record where that holds only while the request asks for it. A list page with an on/off filter ("only the rows that ...") names the conditions
// of the filter once, and the read applies them when the request's parameter has the asked value:
//   "$when": [ { "param": "lowOnly", "where": { "exists": { ... } } },                      applied when the parameter is "true" (the default value asked)
//              { "param": "scope", "equals": "mine", "where": { "owner": "$userEmployee" } } ]
// 1 to 5 entries; the inner where is the where grammar without "$when" and without "byParam"; its entries may not repeat an entry of the where around it or of another entry
// (an entry of a where has one place). The parameter is read as "param:" is (the grid filter f.name or the query value). Only at the top level of a where.
public static class RecordWhereWhen
{
    public const string Key = "$when";
    public const int Max = 5;
    private const string DefaultValue = "true";

    private static IEnumerable<JsonObject> Entries(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>The shape of the entry inside <paramref name="outer"/>: see the head of the file.</summary>
    public static bool Shape(JsonNode? node, JsonObject outer)
    {
        if (node is not JsonArray { Count: >= 1 and <= Max } list || list.Any(e => e is not JsonObject)) return false;
        var taken = new HashSet<string>(outer.Select(o => o.Key), StringComparer.Ordinal);
        foreach (var entry in Entries(list))
        {
            if (entry.Any(p => !PEMS.Application.Definitions.CatalogInputs.Of("where.when").Contains(p.Key))) return false;
            if (EntityJson.Str(entry["param"]) is not { } name || !RecordLookups.Label.IsMatch(name)) return false;
            if (entry["equals"] is { } equals && !(equals is JsonValue && EntityJson.Str(equals) is { Length: > 0 and <= 100 })) return false;
            if (entry["where"] is not JsonObject inner || inner.ContainsKey(Key) || inner.Any(p => p.Value is JsonObject o && o.ContainsKey(RecordWhere.ByParam))) return false;
            if (!RecordWhere.IsWhere(inner, requireEntry: true)) return false;
            if (inner.Any(p => !taken.Add(p.Key))) return false;
        }
        return true;
    }

    /// <summary>The own fields the inner wheres read (for the start-up check of a where's names).</summary>
    public static IEnumerable<string> FieldNames(JsonNode? node) => Entries(node).SelectMany(e => RecordWhere.FieldNames(e["where"] as JsonObject));

    /// <summary>The where with the entry replaced by the inner wheres the request asks for; the where itself when it has no such entry.</summary>
    public static JsonObject? Apply(JsonObject? where, Func<string, string?>? parameter)
    {
        if (where is null || !where.ContainsKey(Key)) return where;
        var applied = new JsonObject();
        foreach (var (name, value) in where) if (name != Key) applied[name] = value?.DeepClone();
        foreach (var entry in Entries(where[Key]))
        {
            var asked = parameter?.Invoke(EntityJson.Str(entry["param"]) ?? "")?.Trim();
            if (!string.Equals(asked, EntityJson.Str(entry["equals"]) ?? DefaultValue, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var (name, value) in entry["where"] as JsonObject ?? []) if (!applied.ContainsKey(name)) applied[name] = value?.DeepClone();
        }
        return applied;
    }
}
