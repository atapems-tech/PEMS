using System.Globalization;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>The two day operators of a fixed <c>where</c> (<see cref="WhereWords"/>), for the rows of one day. The value is <c>"$today"</c>, today moved by
/// whole days (<c>"$today-90d"</c>, <c>"$today+364d"</c>, at most 36500), a date or a parameter.</summary>
public static class WhereDays
{
    public const string BeforeDayEnd = "beforeDayEnd";
    public const string AfterDayStart = "afterDayStart";
    public const string Today = "$today";

    public static bool Is(string op) => op is BeforeDayEnd or AfterDayStart;

    /// <summary>The day a value names: today for <c>"$today"</c> or a blank text, today moved by days for <c>"$today+7d"</c>, the date of a date text, null for
    /// any other text.</summary>
    public static DateTime? Day(string? text, DateTime today)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == Today) return today.Date;
        var moved = text.Trim();
        if (moved.StartsWith(Today, StringComparison.Ordinal))
            return moved.Length >= Today.Length + 3 && moved[Today.Length] is '+' or '-' && moved[^1] == 'd'
                && int.TryParse(moved[Today.Length..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var days) && Math.Abs(days) <= 36500
                    ? today.Date.AddDays(days) : null;
        return DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.Date : null;
    }

    /// <summary>The operator as a comparison the grid filters run: before the first moment of the next day, or after the first moment of the day; null when the
    /// value is not a day.</summary>
    public static GridFilter? Filter(string name, string op, string? text, DateTime today)
    {
        if (Day(text, today) is not { } day) return null;
        return op == BeforeDayEnd ? new GridFilter(name, "lt", day.AddDays(1).ToString("o", CultureInfo.InvariantCulture))
            : new GridFilter(name, "gt", day.ToString("o", CultureInfo.InvariantCulture));
    }

    /// <summary>The filter of a column of dates with a day without a time as the whole day: <c>lte</c> and the end of a <c>range</c> reach its last moment, and
    /// <c>eq</c> is every moment of it. For every filter, in the database and in memory.</summary>
    public static GridFilter Whole(GridFilter f)
    {
        static string? After(string text) => !text.Contains(':') && EntityJson.Convert(typeof(DateTime?), text) is DateTime { TimeOfDay.Ticks: 0 } day
            ? day.AddDays(1).ToString("s", CultureInfo.InvariantCulture) : null;
        return f.Op switch
        {
            "lte" when After(f.Value) is { } next => f with { Op = "lt", Value = next },
            "eq" when After(f.Value) is { } next => f with { Op = "range", Value = f.Value.Trim() + ".." + next },
            "range" when f.Value.Split("..") is [var from, var to] && After(to) is { } next => f with { Value = from + ".." + next },
            _ => f,
        };
    }
}
