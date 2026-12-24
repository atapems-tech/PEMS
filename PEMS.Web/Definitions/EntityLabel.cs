namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1054 (E2): the label of a row, one formatter for entity-options, grid lookups and the grid's <c>labels</c> columns. A label is a property name (<c>"Name"</c>, as before) or a
/// template with <c>{Property}</c> placeholders (<c>"{Code} - {Name}"</c>, <c>"{FirstName} {LastName}"</c>). An empty placeholder drops itself and the literal text that joins it to its
/// neighbour, so <c>"{Code} - {Name}"</c> without a code reads <c>"Name"</c>; the text before the first and after the last placeholder stays only when that placeholder is shown. A label reads only the
/// properties it names (<see cref="Fields"/>), and every one of them must be readable.
/// SCRUM-1177 (B9): in <c>entity-options</c> a placeholder may name a property of a related row, one reference away (<c>"{Name} ({Discipline.Name})"</c>, see <see cref="IsRelated"/>); the grid's
/// lookups and label columns read the row's own properties only.
/// </summary>
public static class EntityLabel
{
    private static readonly System.Text.RegularExpressions.Regex Placeholder = new(@"\{([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)?)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>SCRUM-1177 (B9): true for a placeholder of a related row's property (<c>Discipline.Name</c>: the reference, then the property).</summary>
    public static bool IsRelated(string field) => field.Contains('.');

    /// <summary>True when <paramref name="label"/> is a template (it holds a brace) rather than one property name.</summary>
    public static bool IsTemplate(string? label) => label is not null && (label.Contains('{') || label.Contains('}'));

    /// <summary>The properties a label reads: the placeholders of a template, or the property itself. Empty for a template with no placeholder.</summary>
    public static IReadOnlyList<string> Fields(string? label)
        => label is null ? [] : IsTemplate(label) ? Placeholder.Matches(label).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList() : [label];

    /// <summary>True for a property name, or a template with at least one placeholder and no stray brace.</summary>
    public static bool IsWellFormed(string? label)
        => !string.IsNullOrWhiteSpace(label) && (!IsTemplate(label) || (Placeholder.IsMatch(label) && !Placeholder.Replace(label, "").Any(c => c is '{' or '}')));

    /// <summary>Whether a label is well formed and reads only properties <paramref name="may"/> allows.</summary>
    public static bool Reads(string? label, Func<string, bool> may) => IsWellFormed(label) && Fields(label).All(may);

    /// <summary>
    /// The text of a label; <paramref name="text"/> gives the text of a property of the row. A blank result falls back to <paramref name="fallback"/> (a property), when given.
    /// </summary>
    public static string Format(string label, Func<string, string?> text, string? fallback = null)
    {
        var shown = Compose(label, text);
        return string.IsNullOrWhiteSpace(shown) && !string.IsNullOrEmpty(fallback) ? text(fallback) ?? "" : shown;
    }

    private static string Compose(string label, Func<string, string?> text)
    {
        if (!IsTemplate(label)) return text(label) ?? "";
        var matches = Placeholder.Matches(label);
        if (matches.Count == 0) return "";
        var values = matches.Select(m => text(m.Groups[1].Value)).ToList();
        var body = new System.Text.StringBuilder();
        for (var i = 0; i < matches.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(values[i])) continue;   // dropped with the text that joins it to the part before it
            if (body.Length > 0) body.Append(label, matches[i - 1].Index + matches[i - 1].Length, matches[i].Index - matches[i - 1].Index - matches[i - 1].Length);
            body.Append(values[i]);
        }
        if (body.Length == 0) return "";
        // the text before the first placeholder and after the last one belongs to that placeholder: it stays only when it is shown
        var last = matches[^1];
        return (string.IsNullOrWhiteSpace(values[0]) ? "" : label[..matches[0].Index]) + body + (string.IsNullOrWhiteSpace(values[^1]) ? "" : label[(last.Index + last.Length)..]);
    }
}
