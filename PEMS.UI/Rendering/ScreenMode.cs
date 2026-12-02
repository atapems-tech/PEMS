using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.UI.Rendering;

/// <summary>
/// Screen modes on every component (SCRUM-934, owner decision 2026-12-02, guideline 02 section 1). Any component instance of a page may set
/// <c>options.mode</c>; a component whose own options declare <c>Mode</c> (the data grid, the stepper) maps it in its mode table, and for
/// every other component the page engine writes it on the component's root element as <c>data-mode</c>, so its CSS is scoped by
/// <c>[data-mode="..."]</c>. No mode = the output is unchanged, byte for byte, so no other screen moves.
/// </summary>
public static partial class ScreenMode
{
    /// <summary>The option name every component accepts.</summary>
    public const string Option = "mode";

    /// <summary>A mode name: lower case letters, digits and hyphens (a page or form key, or a general word such as <c>compact</c>).</summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    public static bool IsValid(string? mode) => mode is not null && NamePattern().IsMatch(mode);

    /// <summary>The message of a refused name, the same for components and forms (SCRUM-936).</summary>
    public const string NameRule = "A mode is lower case letters, digits and hyphens (a page or form key, or a general word).";

    /// <summary>The mode an instance's options set, when it is text; anything else is null.</summary>
    public static string? Of(JsonObject? options) =>
        options is not null && options[Option] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    /// <summary>
    /// Writes <c>data-mode</c> on the first element of a component's HTML. The output is returned unchanged when the mode is missing or
    /// not a valid name, when there is no element, or when that element already carries a <c>data-mode</c> (a component with its own mode).
    /// </summary>
    public static string Stamp(string html, string? mode)
    {
        if (!IsValid(mode) || string.IsNullOrEmpty(html)) return html;
        var start = FirstStartTag(html);
        if (start < 0) return html;
        var end = html.IndexOf('>', start);   // attribute values are HTML-encoded, so the first '>' closes the tag
        if (end < 0) return html;
        if (html.AsSpan(start, end - start).Contains(" data-mode=", StringComparison.Ordinal)) return html;
        var at = end > start && html[end - 1] == '/' ? end - 1 : end;
        return html.Insert(at, " data-mode=\"" + mode + "\"");
    }

    private static int FirstStartTag(string html)
    {
        for (var i = 0; i < html.Length - 1; i++)
            if (html[i] == '<' && char.IsAsciiLetter(html[i + 1])) return i;
        return -1;
    }
}
