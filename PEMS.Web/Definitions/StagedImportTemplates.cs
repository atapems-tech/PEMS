using System.Globalization;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, MDR, Robust Flexible DEC, generic engine): the templates of a staged import profile. A template is text with tokens: {name} is a value of the row, {name:format} formats it,
// {a|b|'text'} is the first of the alternatives that has a value (a name, or a quoted text), {now} is the time of the import, {today} its day at midnight. One token alone gives its value as it is (an id stays a number, a date
// stays a date); a template with text around its tokens gives text. No module, entity or field name is known here.

/// <summary>Templates of the staged import: <see cref="Expand"/> for a typed value, <see cref="Text"/> for text, <see cref="Names"/> for the names a template reads.</summary>
public static class StagedImportTemplates
{
    private static readonly Regex Token = new(@"\{([A-Za-z0-9_.\-|' /]+?)(?::([^}|]+))?\}", RegexOptions.Compiled);

    private static bool Blank(object? v) => v is null or DBNull || v is string s && string.IsNullOrWhiteSpace(s);

    private static object? Alternative(string spec, Func<string, object?> token)
    {
        foreach (var part in spec.Split('|', StringSplitOptions.TrimEntries))
        {
            if (part.Length >= 2 && part[0] == '\'' && part[^1] == '\'') return part[1..^1];
            var v = part == "now" ? DateTime.Now : part == "today" ? DateTime.Today : token(part);
            if (!Blank(v)) return v;
        }
        return null;
    }

    private static object? Of(Match m, Func<string, object?> token)
    {
        var v = Alternative(m.Groups[1].Value, token);
        return m.Groups[2].Success && v is IFormattable f ? f.ToString(m.Groups[2].Value, CultureInfo.InvariantCulture) : v;
    }

    /// <summary>The value of a template: one token alone as it is, else the text with each token replaced by its value (empty when it has none).</summary>
    public static object? Expand(string template, Func<string, object?> token)
    {
        if (Token.Match(template) is { Success: true } whole && whole.Length == template.Length) return Of(whole, token);
        return Token.Replace(template, m => EntityJson.Show(Of(m, token)));
    }

    /// <summary>The text of a template; null when it names tokens and every one of them is empty (a part of a joined text that has nothing to say).</summary>
    public static string? Text(string template, Func<string, object?> token)
    {
        var any = false;
        var text = Token.Replace(template, m => { var v = Of(m, token); if (!Blank(v)) any = true; return EntityJson.Show(v); });
        return Token.IsMatch(template) && !any ? null : text;
    }

    /// <summary>The value names a template reads (without the quoted texts, <c>now</c> and <c>today</c>).</summary>
    public static IEnumerable<string> Names(string template)
        => Token.Matches(template).SelectMany(m => m.Groups[1].Value.Split('|', StringSplitOptions.TrimEntries)).Where(n => n.Length > 0 && n[0] != '\'' && n is not ("now" or "today"));
}
