using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the period of a report in a where: <c>"letter-date": { "range": { "from": "param:from", "to": "param:to", "days": 90, "max": 730 } }</c>. Both days count.
/// Without <c>to</c> (or with a text that is no date) the period ends today; without <c>from</c> it is <c>days</c> long (90 when left out); two days in the
/// wrong order are read the other way round; a longer period than <c>max</c> days keeps its end. So every source of one report page reads the same period. Top
/// level of a where only; the name may be a path through a lookup.
/// </summary>
public static class RecordDateRange
{
    public const string Key = "range";
    public const int DefaultDays = 90;

    public static bool IsShape(JsonNode? operand)
        => operand is JsonObject o && o.All(p => CatalogInputs.Of("where.range").Contains(p.Key)) && Param(o["from"]) is not null && Param(o["to"]) is not null
            && new[] { "days", "max" }.All(k => o[k] is null || o[k] is JsonValue v && v.TryGetValue<int>(out var n) && n is >= 1 and <= 3660);

    private static string? Param(JsonNode? node) => Str(node) is { } text && text.StartsWith(WhereWords.ParamPrefix, StringComparison.Ordinal)
        ? text[WhereWords.ParamPrefix.Length..].TrimEnd('?') : null;

    /// <summary>The first and the last day of the period. Pure.</summary>
    public static (DateTime From, DateTime To) Period(string? from, string? to, int days, int? max, DateTime today)
    {
        static DateTime? Day(string? text) => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
        var end = Day(to) ?? today.Date;
        var start = Day(from) ?? end.AddDays(1 - days);
        if (end < start) (start, end) = (end, start);
        if (max is { } most && (end - start).TotalDays > most) start = end.AddDays(-most);
        return (start, end);
    }

    /// <summary>The where with each range replaced by its first day and the day after its last.</summary>
    public static JsonObject Resolve(JsonObject where, Func<string, string?>? parameter, DateTime today)
    {
        if (!where.Any(w => w.Value is JsonObject { Count: 1 } o && o.ContainsKey(Key))) return where;
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (value is not JsonObject { Count: 1 } entry || entry[Key] is not JsonObject range || !IsShape(range))
                { resolved[name] = value?.DeepClone(); continue; }
            var (from, to) = Period(parameter?.Invoke(Param(range["from"])!), parameter?.Invoke(Param(range["to"])!), range["days"]?.GetValue<int>()
                ?? DefaultDays, range["max"]?.GetValue<int>(), today);
            static string Text(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            resolved[name] = new JsonObject { ["gte"] = Text(from), ["lt"] = Text(to.AddDays(1)) };
        }
        return resolved;
    }
}
