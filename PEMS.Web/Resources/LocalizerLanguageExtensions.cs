using System.Globalization;
using Microsoft.Extensions.Localization;

namespace PEMS.Web.Resources;

/// <summary>
/// SCRUM-1013: the text of a key in a fixed language, whatever the page language. The sign-in showcase prints a name in both
/// languages side by side (the Persian name with its English name under it), so one key serves both and the Persian resource
/// holds only Persian text. The lookup is the localizer's own; only the UI culture of this call changes, and it is restored.
/// </summary>
public static class LocalizerLanguageExtensions
{
    public static string In(this IStringLocalizer localizer, string key, string culture)
    {
        var current = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            return localizer[key];
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }
    }
}
