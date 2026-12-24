using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the two day operators of a fixed <c>where</c> (<see cref="EntityFilters"/>), for the rows of one day:
/// <c>"where": { "PlannedStart": { "beforeDayEnd": "param:date?" }, "PlannedFinish": { "afterDayStart": "param:date?" } }</c> keeps the rows whose start is before the end of the day and
/// whose end is after its start (a span that touches the day). The value is <c>"$today"</c>, today moved by whole days (<c>"$today-90d"</c>, <c>"$today+364d"</c>, at most 36500), a date
/// (<c>2026-12-23</c>; a time part is dropped) or a parameter; a missing or blank OPTIONAL
/// parameter is today (it does not drop the condition, as it does for the other operators), so a day list shows today until the user picks a day. A parameter that does not read as a date
/// keeps no row. Both go with a date property only.
/// </summary>
public static class EntityFilterDays
{
    public const string BeforeDayEnd = "beforeDayEnd";
    public const string AfterDayStart = "afterDayStart";
    public const string Today = "$today";

    private const string Shape = "A day operator takes \"$today\", \"$today+7d\", a date or a parameter.";

    public static bool Is(string op) => op is BeforeDayEnd or AfterDayStart;

    /// <summary>The day a value names: today for <c>"$today"</c> or a blank text, today moved by days for <c>"$today+7d"</c>, the date of a date text, null for any other text.</summary>
    public static DateTime? Day(string? text, DateTime today)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == Today) return today.Date;
        var moved = text.Trim();
        if (moved.StartsWith(Today, StringComparison.Ordinal))
            return moved.Length >= Today.Length + 3 && moved[Today.Length] is '+' or '-' && moved[^1] == 'd'
                && int.TryParse(moved[Today.Length..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var days) && Math.Abs(days) <= 36500 ? today.Date.AddDays(days) : null;
        return DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.Date : null;
    }

    /// <summary>The operator as a comparison the grid filters run: before the first moment of the next day, or after the first moment of the day; null when the value is not a day.</summary>
    public static GridFilter? Filter(string name, string op, string? text, DateTime today)
    {
        if (Day(text, today) is not { } day) return null;
        return op == BeforeDayEnd ? new GridFilter(name, "lt", day.AddDays(1).ToString("o", CultureInfo.InvariantCulture)) : new GridFilter(name, "gt", day.ToString("o", CultureInfo.InvariantCulture));
    }

    /// <summary>What is wrong with a day operator on a property of this type with this value, or null: a date property, and <c>"$today"</c>, a date or (where parameters are allowed) a parameter.</summary>
    public static string? Check(Type under, JsonNode? value, bool allowParams)
    {
        if (under != typeof(DateTime)) return "A day operator goes with a date property.";
        if (value is not JsonValue v || v.GetValueKind() != JsonValueKind.String) return Shape;
        if (allowParams && EntityFilters.IsParamValue(value)) return null;
        var text = (string)v!;
        return !string.IsNullOrWhiteSpace(text) && Day(text, DateTime.Today) is not null ? null : Shape;
    }
}
