global using static PEMS.Application.Definitions.EngineWords;

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Definitions;

/// <summary>The engine texts of <c>default-texts.json</c> for the code below the web layer.</summary>
public static partial class EngineWords
{
    public static (string En, string Fa) InBoth(string key, params object?[] values)
    {
        var text = values.Length == 0 ? DefaultTexts.Text(key) : DefaultTexts.Format(key, values);
        return (DefaultTexts.In(text, "en"), DefaultTexts.In(text, "fa"));
    }

    public static string Say(bool persian, string key, params object?[] values)
    {
        var (en, fa) = InBoth(key, values);
        return persian ? fa : en;
    }

    /// <summary>The person who is signed in reads Persian.</summary>
    public static bool IsPersian => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";

    /// <summary>The text in the language of the person who is signed in. A text that is stored and read later by others keeps both languages instead
    /// (<see cref="InBoth"/>).</summary>
    public static string Say(string key, params object?[] values) => Say(IsPersian, key, values);

    /// <summary>What an input of a definition is called (<c>inputName.*</c>). One without a title is its own name: in words in English, as written in
    /// Persian.</summary>
    public static TranslatableText InputName(string name) => DefaultTexts.Find("inputName." + name)
        ?? TranslatableText.Of(("en", Capital().Replace(char.ToUpperInvariant(name[0]) + name[1..], m => " " + m.Value.ToLowerInvariant())), ("fa", name));

    /// <summary>What a fixed value of an input is called (<c>choiceName.*</c>, with the name of the input in front when one word means two things); one
    /// without a title is the value itself.</summary>
    public static TranslatableText ChoiceName(string input, string value) => DefaultTexts.Find($"choiceName.{input}.{value}")
        ?? DefaultTexts.Find("choiceName." + value) ?? TranslatableText.Literal(value);

    [GeneratedRegex("(?<=[a-z0-9])[A-Z]")]
    private static partial Regex Capital();

    /// <summary>What a check found, in the language of the person who is signed in. A finding without a Persian text gets the sentence of its code, or of the
    /// first word of it (<c>finding.*</c>), with the names the English one quotes; without a name the English sentence follows.</summary>
    public static string Finding(bool persian, string code, string english, string? told = null)
    {
        if (!persian || told is not null) return told is not null && persian ? told : english;
        var text = DefaultTexts.Find("finding." + code) ?? DefaultTexts.Find("finding." + code.Split('-')[0]) ?? DefaultTexts.Text("finding.other");
        var names = QuotedName().Matches(english).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Distinct(StringComparer.Ordinal).ToList();
        var detail = names.Count == 0 ? english : string.Join(DefaultTexts.In(DefaultTexts.Text("list.comma"), "fa"), names.Select(n => $"«{n}»"));
        return $"{DefaultTexts.In(text, "fa").TrimEnd('.')}: {detail}";
    }

    [GeneratedRegex("'([^' ][^']*)'|\"([^\"]+)\"")]
    private static partial Regex QuotedName();

    /// <summary>The words of a list with the comma of each language, as a value of another text.</summary>
    public static TranslatableText Joined(IReadOnlyCollection<string> words)
        => TranslatableText.Of(DefaultTexts.Languages
            .Select(l => (l, (string?)string.Join(DefaultTexts.In(DefaultTexts.Text("list.comma"), l), words))).ToArray());

    /// <summary>These texts one after the other, in each language; an empty one is left out.</summary>
    public static TranslatableText Joined(string separator, IEnumerable<TranslatableText> texts)
    {
        var told = texts.Where(t => !t.IsEmpty).ToList();
        return TranslatableText.Of(DefaultTexts.Languages.Select(l => (l, (string?)string.Join(separator, told.Select(t => DefaultTexts.In(t, l))))).ToArray());
    }

    /// <summary>The text the program ships: what the engines write into a definition does not follow a text an administrator changed.</summary>
    public static JsonObject Shipped(string key)
        => DefaultTexts.Shipped(key) is { } text ? ModelFieldLines.Text(DefaultTexts.In(text, "fa"), DefaultTexts.In(text, "en"))
            : throw new KeyNotFoundException($"'{key}' is not an engine text.");
}
