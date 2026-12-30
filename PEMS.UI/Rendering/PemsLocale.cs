using System.Globalization;
using PEMS.UI.Abstractions;

namespace PEMS.UI.Rendering;

/// <summary>
/// Default <see cref="IPemsLocale"/>: the culture is the current UI culture (the host sets it per request, the renderer per call).
/// Dates are shown as yyyy/MM/dd in the Persian calendar for Persian cultures and as ISO yyyy-MM-dd otherwise; numbers use the culture's
/// separators. Date and time values are shown as given: converting a stored UTC value to the user's time zone is the caller's job.
/// </summary>
public sealed class PemsLocale(PemsUiOptions options, IStoredWords? words = null) : IPemsLocale
{
    public CultureInfo Culture => CultureInfo.CurrentUICulture;
    public string DefaultLanguage => options.DefaultLanguage;
    public bool IsRightToLeft => Culture.TextInfo.IsRightToLeft;

    public string Text(TranslatableText? text) => text?.Resolve(Culture, options.DefaultLanguage) ?? "";

    public string Stored(TranslatableText? text)
        => text is { Texts.Count: 1 } && text.Texts.TryGetValue(TranslatableText.NeutralKey, out var stored) ? words?.Of(stored) ?? stored : Text(text);

    public string Format(object? value, ValueKind kind = ValueKind.Auto)
    {
        switch (value)
        {
            case null:
                return "";
            case string s:
                return s;
            case DateOnly d when kind is ValueKind.Auto or ValueKind.Date or ValueKind.DateTime:
                return Digits(FormatDate(d.ToDateTime(TimeOnly.MinValue), withTime: false));
            case DateTime dt when kind is ValueKind.Auto or ValueKind.Date or ValueKind.DateTime:
                return Digits(FormatDate(dt, withTime: kind == ValueKind.DateTime || (kind == ValueKind.Auto && dt.TimeOfDay != TimeSpan.Zero)));
            case DateTimeOffset dto when kind is ValueKind.Auto or ValueKind.Date or ValueKind.DateTime:
                return Digits(FormatDate(dto.DateTime, withTime: kind == ValueKind.DateTime || (kind == ValueKind.Auto && dto.TimeOfDay != TimeSpan.Zero)));
            case decimal or double or float:
                return Digits(((IFormattable)value).ToString("#,##0.##########", Culture));
            case byte or sbyte or short or ushort or int or uint or long or ulong:
                return Digits(((IFormattable)value).ToString("#,##0", Culture));
            case bool b:
                return b ? "true" : "false";
            case IFormattable f:
                return f.ToString(null, Culture);
            default:
                return value.ToString() ?? "";
        }
    }

    private string FormatDate(DateTime date, bool withTime)
    {
        var usePersian = options.Calendar == CalendarMode.Persian
            || (options.Calendar == CalendarMode.Auto && Culture.TwoLetterISOLanguageName == "fa");
        return PemsDates.Day(date, usePersian) + (withTime ? " " + PemsDates.Clock(date) : "");
    }

    public string Digits(string s) => options.UseNativeDigits && Culture.TwoLetterISOLanguageName == "fa" ? PemsDates.PersianDigits(s) : s;
}
