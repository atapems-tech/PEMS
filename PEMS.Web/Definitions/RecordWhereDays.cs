using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1398: the rows of a day in a where of a record source, for a span that touches it:
//   "planned-start": { "beforeDayEnd": "param:date?" }, "planned-finish": { "afterDayStart": "param:date?" }
// The value is "$today", today moved by days ("$today-90d"), a date or a parameter; an optional parameter without a value is today. A text that is no day keeps no row.

/// <summary>The two day operators of a record where: they become a plain comparison with the first moment of the next day, or of the day.</summary>
public static class RecordWhereDays
{
    public static bool IsShape(string op, JsonNode? operand)
        => EntityFilterDays.Is(op) && EntityJson.Str(operand) is { Length: > 0 } text && (text.StartsWith(EntityFilters.ParamPrefix, StringComparison.Ordinal) || EntityFilterDays.Day(text, DateTime.Today) is not null);

    private static bool IsEntry(JsonNode? value) => value is JsonObject entry && entry.Any(p => EntityFilterDays.Is(p.Key));
    private static IEnumerable<JsonObject> Groups(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();
    public static bool Has(JsonObject where) => where.Any(e => IsEntry(e.Value) || e.Key.StartsWith('$') && Groups(e.Value).Any(Has));

    /// <summary>The where with its bound day operators as comparisons; null when a value is no day. Pure.</summary>
    public static JsonObject? Resolve(JsonObject where, DateTime today)
    {
        var resolved = (JsonObject)where.DeepClone();
        foreach (var (name, value) in where)
        {
            if (name.StartsWith('$') && value is JsonArray groups)
            {
                var inner = Groups(groups).Select(g => Resolve(g, today)).ToList();
                if (inner.Contains(null)) return null;
                resolved[name] = new JsonArray(inner.ToArray<JsonNode?>());
            }
            else if (IsEntry(value))
            {
                var compared = new JsonObject();
                foreach (var (op, operand) in (JsonObject)value!)
                {
                    if (!EntityFilterDays.Is(op)) { compared[op] = operand?.DeepClone(); continue; }
                    if (EntityFilterDays.Filter(name, op, EntityJson.Str(operand), today) is not { } filter) return null;
                    compared[filter.Op] = filter.Value;
                }
                resolved[name] = compared;
            }
        }
        return resolved;
    }
}
