using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.UI.Rendering;

/// <summary>
/// Typed Baseline (owner decision 2026-12-02, guideline 02 section 1; SCRUM-934, named variant by SCRUM-1024). A component's base variant
/// <c>default</c> is its baseline look; a screen that shows it differently sets <c>options.variant</c> (a general look name: <c>minimal</c>,
/// <c>toolbar</c>, <c>icons</c>, never a screen name) and <c>options.size</c> (<c>sm</c>, <c>md</c>, <c>lg</c>). Every component instance of a
/// page accepts both. A component whose own options declare one of them maps it itself (its variant table); for every other component the
/// page engine writes them on the component's root as <c>data-pems-variant</c> and <c>data-pems-size</c>, so its CSS is scoped by
/// <c>[data-pems-variant="..."]</c>. Without them, or with the variant <c>default</c>, the output is unchanged, byte for byte.
/// </summary>
public static partial class ComponentLook
{
    /// <summary>The look option names every component accepts.</summary>
    public const string Variant = "variant";
    public const string Size = "size";
    public static readonly IReadOnlyList<string> Options = [Variant, Size];

    /// <summary>SCRUM-1217: the third shared setting, extra classes after the component's own; the page engine adds them to the root of a component that
    /// does not map css itself.</summary>
    public const string Css = "css";

    /// <summary>The pattern of a css setting: class names (letters, digits, hyphens, underscores, colons, slashes) separated by spaces.</summary>
    public const string CssPatternText = "^[A-Za-z0-9_:/ -]{0,300}$";

    [GeneratedRegex(CssPatternText, RegexOptions.CultureInvariant)]
    private static partial Regex CssPattern();

    public static bool IsValidCss(string? css) => css is not null && CssPattern().IsMatch(css);

    /// <summary>The base variant: the baseline look, the same as no variant (SCRUM-1024).</summary>
    public const string Default = "default";

    /// <summary>The name the look input had before SCRUM-1024, still read as the variant of a component that gives <c>type</c> no meaning of its own.</summary>
    public const string LegacyVariant = "type";

    /// <summary>The attribute an option is written as on the component's root.</summary>
    public static string AttributeOf(string option) => "data-pems-" + option;

    /// <summary>The pattern of a look name: lower case letters, digits and hyphens.</summary>
    public const string NamePatternText = "^[a-z0-9][a-z0-9-]{0,63}$";

    /// <summary>
    /// SCRUM-1213: the schema annotation of a look option the manifest generator adds for a component that does not declare it itself, so every
    /// manifest shows <c>variant</c> (default <c>default</c>) while the page engine, not the component, applies it.
    /// </summary>
    public const string EngineProvided = "x-pems-engine";

    /// <summary>A look name: lower case letters, digits and hyphens.</summary>
    [GeneratedRegex(NamePatternText, RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>The message of a refused name, the same for components and forms (SCRUM-936).</summary>
    public const string NameRule =
        "A variant or size is a general look name in lower case letters, digits and hyphens (default, minimal, toolbar, icons; sm, md, lg), "
        + "never a screen name.";

    public static bool IsValid(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>A variant as a component reads it: the base variant <c>default</c> is the same as none (null).</summary>
    public static string? Named(string? variant) => variant == Default ? null : variant;

    /// <summary>
    /// SCRUM-1024: moves a legacy <c>type</c> of the options to <c>variant</c> when the component gives <c>type</c> no meaning of its own and the
    /// options set no variant, so a definition written before the rename keeps its look. Returns whether it moved.
    /// </summary>
    public static bool ReadLegacy(JsonObject? options, bool declaresType)
    {
        if (options is null || declaresType || !options.ContainsKey(LegacyVariant) || options.ContainsKey(Variant)) return false;
        var value = options[LegacyVariant];
        options.Remove(LegacyVariant);
        options[Variant] = value;
        return true;
    }

    /// <summary>The value of a look option when it is text; anything else is null.</summary>
    public static string? Of(JsonObject? options, string option) =>
        options is not null && options[option] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    /// <summary>
    /// Writes <c>data-pems-variant</c>/<c>data-pems-size</c> on the first element of a component's HTML for the given values. A value that is
    /// missing or not a valid name, the base variant <c>default</c>, or an attribute the element already carries, is skipped; with nothing to
    /// write the HTML is returned unchanged.
    /// </summary>
    public static string Stamp(string html, string? variant, string? size = null, string? css = null)
    {
        variant = Named(variant);
        css = IsValidCss(css) && !string.IsNullOrWhiteSpace(css) ? string.Join(" ", css.Split(' ', StringSplitOptions.RemoveEmptyEntries)) : null;
        if (string.IsNullOrEmpty(html) || (!IsValid(variant) && !IsValid(size) && css is null)) return html;
        var start = FirstStartTag(html);
        if (start < 0) return html;
        var end = html.IndexOf('>', start);   // attribute values are HTML-encoded, so the first '>' closes the tag
        if (end < 0) return html;
        if (css is not null)
        {
            // SCRUM-1217: the css setting goes after the component's own classes
            var classAt = html.IndexOf(" class=\"", start, end - start, StringComparison.Ordinal);
            if (classAt >= 0)
            {
                var close = html.IndexOf('"', classAt + 8);
                var hasOwn = close > classAt + 8;
                html = html.Insert(close, (hasOwn ? " " : "") + css);
                end += (hasOwn ? 1 : 0) + css.Length;
            }
            else
            {
                var insertAt = start + 1;
                while (insertAt < end && char.IsAsciiLetterOrDigit(html[insertAt])) insertAt++;
                html = html.Insert(insertAt, " class=\"" + css + "\"");
                end += css.Length + 9;
            }
        }
        var tag = html.AsSpan(start, end - start);
        var add = "";
        foreach (var (option, value) in new[] { (Variant, variant), (Size, size) })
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
