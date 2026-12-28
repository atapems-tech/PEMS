global using static PEMS.Application.Definitions.EngineWords;

using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Definitions;

/// <summary>The engine texts of <c>default-texts.json</c> for the code below the web layer.</summary>
public static class EngineWords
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

    /// <summary>The words of a list with the comma of each language, as a value of another text.</summary>
    public static TranslatableText Joined(IReadOnlyCollection<string> words)
        => TranslatableText.Of(DefaultTexts.Languages
            .Select(l => (l, (string?)string.Join(DefaultTexts.In(DefaultTexts.Text("list.comma"), l), words))).ToArray());

    /// <summary>The text the program ships: what the engines write into a definition does not follow a text an administrator changed.</summary>
    public static JsonObject Shipped(string key)
        => DefaultTexts.Shipped(key) is { } text ? ModelFieldLines.Text(DefaultTexts.In(text, "fa"), DefaultTexts.In(text, "en"))
            : throw new KeyNotFoundException($"'{key}' is not an engine text.");
}
