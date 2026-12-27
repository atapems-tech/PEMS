using System.Globalization;

namespace PEMS.UI;

/// <summary>SCRUM-543: a date and time given as ISO text, as the date-time field shows and posts it. An empty or unreadable text gives an empty text.</summary>
public static class DateTimeText
{
    private static readonly PersianCalendar Persian = new();
    private static readonly string[] Formats =
        ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd"];

    /// <summary>The posted text <c>yyyy-MM-ddTHH:mm</c>.</summary>
    public static string Iso(string? text) => Parse(text)?.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture) ?? "";

    /// <summary>The Jalali text <c>yyyy/MM/dd HH:mm</c>.</summary>
    public static string Jalali(string? text) => Parse(text) is { } d
        ? $"{Persian.GetYear(d):D4}/{Persian.GetMonth(d):D2}/{Persian.GetDayOfMonth(d):D2} {d.ToString("HH:mm", CultureInfo.InvariantCulture)}"
        : "";

    private static DateTime? Parse(string? text)
        => !string.IsNullOrWhiteSpace(text) && DateTime.TryParseExact(text.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d
            : null;
}
