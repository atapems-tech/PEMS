using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1087: the named period of a report in a where:
//   "transaction-date": { "period": { "type": "param:periodType?", "from": "param:from?", "to": "param:to?" } }
// "type" is Day (when left out), Month or CustomRange, fixed or from the request; "from" is the day, a day of the month, or the first day of the range (today when left out, except for a
// range, which needs both days); "to" is the last day of a range, counted in full. The rules are those of ReportingPeriod, so every source of a report page reads the same period.
// A period that cannot be worked out (an unknown type, a range without both days or with the days in the wrong order) keeps no row. It stands where a field condition stands, also in "$or".
public static class RecordPeriodWhere
{
    public const string Key = "period";
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("where.period");

    /// <summary>The shape of the operand of <see cref="Key"/>: one to three texts.</summary>
    public static bool IsShape(JsonNode? operand)
        => operand is JsonObject { Count: > 0 } period && period.All(p => Inputs.Contains(p.Key) && EntityJson.Str(p.Value) is { Length: > 0 and <= 100 });

    /// <summary>The first moment of the period and the first moment after it; null when it cannot be worked out. Pure.</summary>
    public static (DateTime Start, DateTime End)? Period(string? type, string? from, string? to, DateTime now)
    {
        static DateTime? Day(string? text) => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.Date : null;
        var kind = PeriodType.Day;
        if (!string.IsNullOrWhiteSpace(type) && !(Enum.TryParse(type.Trim(), ignoreCase: true, out kind) && Enum.IsDefined(kind))) return null;
        if (!string.IsNullOrWhiteSpace(from) && Day(from) is null || kind == PeriodType.Week) return null;   // a week needs a first day of the week, which no definition states yet
        var (first, last) = (Day(from), Day(to));
        if (kind == PeriodType.CustomRange && (first is null || last is null || last < first)) return null;
        var range = ReportingPeriod.Resolve(kind, first ?? now, last);
        return (range.Start, range.End);
    }

    /// <summary>The where with each period replaced by its first day and the day after its last, at the top level and in the groups; before the parameters are bound, since a period reads its own.</summary>
    public static JsonObject Resolve(JsonObject where, Func<string, string?>? parameter, DateTime now)
    {
        if (!Has(where)) return where;
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
            resolved[name] = value switch
            {
                JsonObject { Count: 1 } entry when entry[Key] is JsonObject period => Bounds(period, parameter, now),
                JsonArray groups when name.StartsWith('$') => new JsonArray(groups.Select(g => g is JsonObject group && Has(group) ? Resolve(group, parameter, now) : g?.DeepClone()).ToArray()),
                _ => value?.DeepClone(),
            };
        return resolved;
    }

    private static bool Has(JsonObject where)
        => where.Any(e => e.Value is JsonObject { Count: 1 } entry && entry.ContainsKey(Key) || e.Key.StartsWith('$') && e.Value is JsonArray groups && groups.OfType<JsonObject>().Any(Has));

    private static JsonObject Bounds(JsonObject period, Func<string, string?>? parameter, DateTime now)
    {
        string? Read(string key) => EntityJson.Str(period[key]) is { } text && text.StartsWith(EntityFilters.ParamPrefix, StringComparison.Ordinal)
            ? parameter?.Invoke(text[EntityFilters.ParamPrefix.Length..].TrimEnd('?')) : EntityJson.Str(period[key]);
        static string Text(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return Period(Read("type"), Read("from"), Read("to"), now) is { } range
            ? new JsonObject { ["gte"] = Text(range.Start), ["lt"] = Text(range.End) }
            : new JsonObject { ["gte"] = "9999-12-31", ["lt"] = "1900-01-01" };   // no day fits
    }
}
