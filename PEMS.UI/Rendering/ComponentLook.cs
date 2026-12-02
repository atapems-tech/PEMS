using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.UI.Rendering;

/// <summary>
/// Typed Baseline (owner decision 2026-12-02, guideline 02 section 1; SCRUM-934). A component's default is its baseline look; a screen
/// that shows it differently sets <c>options.type</c> (a general look name: <c>minimal</c>, <c>outline</c>, <c>toolbar</c>, <c>icons</c>,
/// never a screen name) and <c>options.size</c> (<c>sm</c>, <c>md</c>, <c>lg</c>). Any component instance of a page accepts both. A
/// component whose own options declare one of them maps it itself (its type table, or its own meaning such as the HTML type of a
/// button); for every other component the page engine writes them on the component's root as <c>data-pems-type</c> and
/// <c>data-pems-size</c>, so its CSS is scoped by <c>[data-pems-type="..."]</c>. Without them the output is unchanged, byte for byte.
/// </summary>
public static partial class ComponentLook
{
    /// <summary>The look option names every component accepts.</summary>
    public const string Type = "type";
    public const string Size = "size";
    public static readonly IReadOnlyList<string> Options = [Type, Size];

    /// <summary>The attribute an option is written as on the component's root.</summary>
    public static string AttributeOf(string option) => "data-pems-" + option;

    /// <summary>A look name: lower case letters, digits and hyphens.</summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>The message of a refused name, the same for components and forms (SCRUM-936).</summary>
    public const string NameRule = "A type or size is a general look name in lower case letters, digits and hyphens (minimal, outline, toolbar, icons; sm, md, lg), never a screen name.";

    public static bool IsValid(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>The value of a look option when it is text; anything else is null.</summary>
    public static string? Of(JsonObject? options, string option) =>
        options is not null && options[option] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    /// <summary>
    /// Writes <c>data-pems-type</c>/<c>data-pems-size</c> on the first element of a component's HTML for the given values. A value that is
    /// missing or not a valid name, or an attribute the element already carries, is skipped; with nothing to write the HTML is returned
    /// unchanged.
    /// </summary>
    public static string Stamp(string html, string? type, string? size = null)
    {
        if (string.IsNullOrEmpty(html) || (!IsValid(type) && !IsValid(size))) return html;
        var start = FirstStartTag(html);
        if (start < 0) return html;
        var end = html.IndexOf('>', start);   // attribute values are HTML-encoded, so the first '>' closes the tag
        if (end < 0) return html;
        var tag = html.AsSpan(start, end - start);
        var add = "";
        foreach (var (option, value) in new[] { (Type, type), (Size, size) })
            if (IsValid(value) && !tag.Contains(" " + AttributeOf(option) + "=", StringComparison.Ordinal))
                add += " " + AttributeOf(option) + "=\"" + value + "\"";
        if (add.Length == 0) return html;
        var at = end > start && html[end - 1] == '/' ? end - 1 : end;
        if (at < end && html[at - 1] == ' ') at--;   // "<hr />" keeps its space before "/>"
        return html.Insert(at, add);
    }

    private static int FirstStartTag(string html)
    {
        for (var i = 0; i < html.Length - 1; i++)
            if (html[i] == '<' && char.IsAsciiLetter(html[i + 1])) return i;
        return -1;
    }
}
