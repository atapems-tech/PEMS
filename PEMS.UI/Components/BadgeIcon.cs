using System.Text.RegularExpressions;

namespace PEMS.UI.Components;

/// <summary>The icon before the word of a badge, so its meaning is not only a colour. A number or a long text has none. Scripts draw the same with
/// <c>PemsDom.markBadge</c>.</summary>
internal static partial class BadgeIcon
{
    private const int LongestWord = 28;

    [GeneratedRegex(@"^[\d.,%+\-/]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    public static string? Of(Tone? tone, string text) => tone is null || text.Length is 0 or > LongestWord || Number().IsMatch(text) ? null : tone switch
    {
        Tone.Success => "bi-check-circle",
        Tone.Danger => "bi-x-circle",
        Tone.Warning => "bi-exclamation-triangle",
        Tone.Info => "bi-info-circle",
        Tone.Primary => "bi-arrow-repeat",
        _ => "bi-dash-circle"
    };
}
