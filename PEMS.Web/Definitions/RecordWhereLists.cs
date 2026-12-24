using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1374: a list the request gives as one text (the ticked rows of a grid) in a where of a record source:
//   "id": { "in": "param:ids" }        the rows of the list; without a value no row
//   "id": { "in": "param:ids?" }       optional: without a value the condition is dropped
// The parts stand between commas, semicolons or blanks; a part given twice counts once, a part that is no value of the field is refused. "notIn" reads its list the same way (without a value
// in a required list no row is kept). It stands where a field condition stands, also in "$or" and "$all".
public static class RecordWhereLists
{
    private static readonly char[] Separators = [',', ';', ' ', '\t', '\r', '\n'];

    public static bool IsShape(JsonNode? operand) => EntityJson.Str(operand) is { } text && text.StartsWith(EntityFilters.ParamPrefix, StringComparison.Ordinal) && text.TrimEnd('?').Length > EntityFilters.ParamPrefix.Length;

    /// <summary>The parts of a list text, each once, in their order. Pure.</summary>
    public static List<string> Parts(string? text) => (text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();

    private static bool IsEntry(JsonNode? value) => value is JsonObject entry && (IsShape(entry["in"]) || IsShape(entry["notIn"]));
    public static bool Has(JsonObject where) => where.Any(e => IsEntry(e.Value) || e.Key.StartsWith('$') && e.Value is JsonArray groups && groups.OfType<JsonObject>().Any(Has));

    /// <summary>The where with each list of the request in place of its parameter; null when a required one is not given, so no row is kept. Pure.</summary>
    public static JsonObject? Resolve(JsonObject where, Func<string, string?>? parameter)
    {
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (name.StartsWith('$') && value is JsonArray groups)
            {
                var kept = new JsonArray();
                foreach (var group in groups)
                    if (group is not JsonObject part) kept.Add(group?.DeepClone());
                    else if (Resolve(part, parameter) is { } inner) kept.Add(inner);
                    else return null;
                resolved[name] = kept;
                continue;
            }
            if (!IsEntry(value)) { resolved[name] = value?.DeepClone(); continue; }
            var entry = new JsonObject();
            foreach (var (op, operand) in (JsonObject)value!)
            {
                if (op is not ("in" or "notIn") || !IsShape(operand)) { entry[op] = operand?.DeepClone(); continue; }
                var asked = EntityJson.Str(operand)![EntityFilters.ParamPrefix.Length..];
                var parts = Parts(parameter?.Invoke(asked.TrimEnd('?')));
                if (parts.Count > 0) entry[op] = new JsonArray(parts.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());
                else if (!asked.EndsWith('?')) return null;
            }
            if (entry.Count > 0) resolved[name] = entry;
        }
        return resolved;
    }
}
