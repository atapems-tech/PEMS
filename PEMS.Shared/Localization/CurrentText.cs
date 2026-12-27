using System.Globalization;

namespace PEMS.Shared.Localization;

/// <summary>A message the server writes for the person who is signed in, in their language; use it with <c>using static</c>.</summary>
/// <remarks>For a text that is stored and read later by others keep both languages instead (<c>TranslatableText</c>).</remarks>
public static class CurrentText
{
    public static string T(string fa, string en) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;
}
