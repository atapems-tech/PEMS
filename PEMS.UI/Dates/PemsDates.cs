using System.Globalization;

namespace PEMS.UI;

/// <summary>
/// The one place that turns a date or an instant into display text: Jalali with Persian digits for a Persian reader, ISO for any other. Views call
/// <c>@PemsDates.Date(x)</c>, <c>DateTime</c> or <c>Time</c> and never write a format string. A null value gives null, which a page can replace with
/// <c>?? "-"</c>. The values are DateTime, DateTimeOffset, DateOnly, TimeOnly or null; a dynamic value works because the parameter is <c>object</c>.
/// </summary>
public static class PemsDates
{
    private static readonly PersianCalendar Calendar = new();

    private static bool Persian => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";

    /// <summary>A date: <c>2026-11-15</c>, in Persian <c>۱۴۰۵/۰۸/۲۴</c>.</summary>
    public static string? Date(object? value) => Moment(value) is { } at ? Shown(Day(at, Persian)) : value?.ToString();

    /// <summary>A date and a time to the minute: <c>2026-11-15 09:30</c>.</summary>
    public static string? DateTime(object? value) => Moment(value) is { } at ? Shown(Day(at, Persian) + " " + Clock(at)) : value?.ToString();

    /// <summary>A time to the minute: <c>09:30</c>.</summary>
    public static string? Time(object? value) => Moment(value) is { } at ? Shown(Clock(at)) : value?.ToString();

    /// <summary>How long something took, in minutes and seconds: <c>4:05</c>.</summary>
    public static string Length(TimeSpan time) => Shown(string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes}:{time.Seconds:D2}"));

    /// <summary>A month given as <c>2026-04</c>: the month of its first day, in Persian <c>۱۴۰۵/۰۱</c>; another text stays.</summary>
    public static string Month(string month)
        => !System.DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? month
            : Persian ? Shown(Day(at, persian: true)[..7]) : month;

    /// <summary>The day in Latin digits, <c>yyyy/MM/dd</c> of the Persian calendar or <c>yyyy-MM-dd</c>; a day the Persian calendar does not know is ISO.</summary>
    internal static string Day(System.DateTime at, bool persian)
        => persian && at >= Calendar.MinSupportedDateTime && at <= Calendar.MaxSupportedDateTime
            ? $"{Calendar.GetYear(at):D4}/{Calendar.GetMonth(at):D2}/{Calendar.GetDayOfMonth(at):D2}"
            : at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Clock(System.DateTime at) => at.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The text with its Latin digits as Persian ones; no separator is added.</summary>
    internal static string PersianDigits(string text) => string.Create(text.Length, text, static (span, from) =>
    {
        for (var i = 0; i < from.Length; i++) span[i] = from[i] is >= '0' and <= '9' ? (char)('\u06F0' + (from[i] - '0')) : from[i];
    });

    private static string Shown(string text) => Persian ? PersianDigits(text) : text;

    private static System.DateTime? Moment(object? value) => value switch
    {
        System.DateTime at => at,
        DateTimeOffset at => at.DateTime,
        DateOnly day => day.ToDateTime(TimeOnly.MinValue),
        TimeOnly time => System.DateTime.MinValue + time.ToTimeSpan(),
        _ => null
    };
}
