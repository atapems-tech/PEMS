using System.Globalization;
using System.Text.Json.Nodes;

namespace PEMS.UI.Abstractions;

/// <summary>
/// SCRUM-1247 (Robust Flexible DEC, option C of the 2026-12-09 definitions report): the standard texts the engines give a place whose meaning they know, so a definition
/// does not repeat them. A text written in the definition always wins; these are used only when it is left out. The validation messages have their own home
/// (ValidationMessages in PEMS.Web, by constraint code). Every text here is in both languages; changing one changes every screen that relies on it.
/// SCRUM-1279 (ADR-0008, guideline 10 section 7a): the texts are data, <c>default-texts.json</c> next to this file (an embedded resource), not literals in code;
/// the engine messages of the change sets, the migrator and the staged import live there too, by key.
/// </summary>
public static class DefaultTexts
{
    private const string Resource = "PEMS.UI.Abstractions.default-texts.json";

    /// <summary>The languages every text of the resource has.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["en", "fa"];

    private static readonly (Dictionary<string, TranslatableText> Columns, Dictionary<string, TranslatableText> RowActions, Dictionary<string, TranslatableText> Texts,
        Dictionary<string, string> RowActionIcons) Data = Load();

    /// <summary>The main submit button of a form (<see cref="FormDefinition.SubmitLabel"/>).</summary>
    public static TranslatableText Save { get; } = Text("save");

    /// <summary>The header of a grid column of type <c>actions</c>.</summary>
    public static TranslatableText ActionsColumn { get; } = Text("actionsColumn");

    /// <summary>The header of a grid column left out of its definition: <c>actions</c> columns, then the column key; null when there is no standard text.</summary>
    public static TranslatableText? ColumnHeader(string? key, string? type)
        => type == "actions" ? ActionsColumn : key is not null && Data.Columns.TryGetValue(key, out var t) ? t : null;

    /// <summary>The label of a grid row action left out of its definition, by action key; null when there is no standard text.</summary>
    public static TranslatableText? RowActionLabel(string? key) => key is not null && Data.RowActions.TryGetValue(key, out var t) ? t : null;

    /// <summary>The icon of a grid row action that names none, by action key; null when there is no standard icon (the action shows its label).</summary>
    public static string? RowActionIcon(string? key) => key is not null && Data.RowActionIcons.TryGetValue(key, out var icon) ? icon : null;

    /// <summary>The last resort when a definition leaves out a text that has no standard: the key itself in both languages (the definition stays valid; the editor shows it).</summary>
    public static TranslatableText Fallback(string? key) => TranslatableText.Literal(key);

    /// <summary>The keys of the engine texts (<see cref="Text"/>), for the tests.</summary>
    public static IReadOnlyCollection<string> Keys => Data.Texts.Keys;

    /// <summary>The engine text of the key, in both languages; an unknown key is a programming error.</summary>
    public static TranslatableText Text(string key)
        => Data.Texts.TryGetValue(key, out var t) ? t : throw new KeyNotFoundException($"'{key}' is not a text of {Resource}.");

    /// <summary>The engine text of the key, or null when the resource has no such key (a value shown as is).</summary>
    public static TranslatableText? Find(string key) => Data.Texts.TryGetValue(key, out var t) ? t : null;

    /// <summary>
    /// The engine text of the key with its placeholders {0}, {1}, ... filled, in each language (numbers in the invariant culture). An argument that is a
    /// <see cref="TranslatableText"/> gives each language its own text.
    /// </summary>
    public static TranslatableText Format(string key, params object?[] args)
    {
        var template = Text(key);
        return TranslatableText.Of(Languages.Select(lang => (lang, (string?)string.Format(CultureInfo.InvariantCulture, In(template, lang),
            args.Select(a => a is TranslatableText t ? In(t, lang) : a).ToArray()))).ToArray());
    }

    /// <summary>The text in one language (the slug, e.g. <c>fa</c>); when the language is missing, the text <see cref="TranslatableText.Resolve"/> picks.</summary>
    public static string In(TranslatableText text, string language)
        => text.Texts.TryGetValue(language, out var hit) ? hit : text.Resolve(CultureInfo.InvariantCulture, language);

    /// <summary>The text as the JSON map a definition writes, <c>{ "en": ..., "fa": ... }</c>.</summary>
    public static JsonObject Json(TranslatableText text)
    {
        var json = new JsonObject();
        foreach (var (lang, value) in text.Texts) json[lang] = value;
        return json;
    }

    private static (Dictionary<string, TranslatableText>, Dictionary<string, TranslatableText>, Dictionary<string, TranslatableText>, Dictionary<string, string>) Load()
    {
        using var stream = typeof(DefaultTexts).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException("The embedded default-texts.json is missing.");
        var root = JsonNode.Parse(stream)!.AsObject();
        Dictionary<string, TranslatableText> Group(string name)
        {
            var map = new Dictionary<string, TranslatableText>(StringComparer.Ordinal);
            if (root[name] is JsonObject group)
                foreach (var (key, value) in group)
                    map[key] = TranslatableText.Of(Languages.Select(lang => (lang, (string?)(value?[lang]?.GetValue<string>()
                        ?? throw new InvalidOperationException($"default-texts.json: {name}.{key} has no '{lang}' text.")))).ToArray());
            return map;
        }
        var icons = root["rowActionIcons"]!.AsObject().ToDictionary(i => i.Key, i => i.Value!.GetValue<string>(), StringComparer.Ordinal);
        return (Group("columns"), Group("rowActions"), Group("texts"), icons);
    }
}
