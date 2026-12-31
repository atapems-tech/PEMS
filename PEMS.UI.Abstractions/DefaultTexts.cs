using System.Globalization;
using System.Text.Json.Nodes;

namespace PEMS.UI.Abstractions;

/// <summary>How an act of a flow looks: the tone of its line in the history and of its button, and whether the button asks first.</summary>
public sealed record FlowActLook(string Key, string Tone, string Button, bool Confirm);

/// <summary>The standard texts the engines give a place whose meaning they know, so a definition does not repeat them.</summary>
public static class DefaultTexts
{
    private const string Resource = "PEMS.UI.Abstractions.default-texts.json";

    /// <summary>The languages every text of the resource has.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["en", "fa"];

    // where the standard header of a column and the standard label of a row action stand among the texts: columns.status, rowActions.edit
    private const string Columns = "columns", RowActions = "rowActions", States = "states";

    private sealed record Resources(Dictionary<string, TranslatableText> Texts, Dictionary<string, string> RowActionIcons,
        Dictionary<string, FlowActLook> FlowActs);

    private static readonly Resources Data = Load();

    private static volatile IReadOnlyDictionary<string, TranslatableText> _changed = new Dictionary<string, TranslatableText>(StringComparer.Ordinal);

    private static int _revision;

    /// <summary>Moves with every <see cref="Change"/>: what was made with the texts of another revision is made again.</summary>
    public static int Revision => Volatile.Read(ref _revision);

    /// <summary>These engine texts are changed from now on, by key; a language left out keeps its text of the resource, an unknown key says nothing.</summary>
    public static void Change(IReadOnlyDictionary<string, TranslatableText> texts)
    {
        var changed = new Dictionary<string, TranslatableText>(StringComparer.Ordinal);
        foreach (var (key, text) in texts)
            if (Data.Texts.TryGetValue(key, out var shipped))
                changed[key] = Languages.Aggregate(shipped, (all, lang) => text.Texts.TryGetValue(lang, out var own) ? all.With(lang, own) : all);
        _changed = changed;
        Interlocked.Increment(ref _revision);
    }

    /// <summary>The engine text the program ships, whatever is changed; null for an unknown key.</summary>
    public static TranslatableText? Shipped(string key) => Data.Texts.GetValueOrDefault(key);

    /// <summary>The main submit button of a form (<see cref="FormDefinition.SubmitLabel"/>).</summary>
    public static TranslatableText Save => Text("save");

    public static TranslatableText ActionsColumn => Text("actionsColumn");

    /// <summary>The arrow from one thing to the next, the way the language reads.</summary>
    public static TranslatableText Arrow => Text("ui.arrow");

    /// <summary>The header of a grid column left out of its definition: <c>actions</c> columns, then the column key; null when there is no standard
    /// text.</summary>
    public static TranslatableText? ColumnHeader(string? key, string? type)
        => type == "actions" ? ActionsColumn : Find($"{Columns}.{key}");

    /// <summary>The label of a grid row action left out of its definition, by action key; null when there is no standard text.</summary>
    public static TranslatableText? RowActionLabel(string? key) => Find($"{RowActions}.{key}");

    /// <summary>The text of a common status, step or choice left out of its definition, by slug; null when there is no standard text.</summary>
    public static TranslatableText? State(string? slug) => Find($"{States}.{slug}");

    /// <summary>The icon of a grid row action that names none, by action key; null when there is no standard icon (the action shows its label).</summary>
    public static string? RowActionIcon(string? key) => key is not null && Data.RowActionIcons.TryGetValue(key, out var icon) ? icon : null;

    /// <summary>The look of an act a flow names (Approve, Reject); its text is <c>flowAct.{key}</c>. Null for an act of its own.</summary>
    public static FlowActLook? FlowAct(string? act) => Data.FlowActs.GetValueOrDefault(act ?? "");

    /// <summary>The last resort when a definition leaves out a text that has no standard: the key itself in both languages (the definition stays valid; the
    /// editor shows it).</summary>
    public static TranslatableText Fallback(string? key) => TranslatableText.Literal(key);

    public static IReadOnlyCollection<string> Keys => Data.Texts.Keys;

    /// <summary>The engine text of the key, in both languages; an unknown key is a programming error.</summary>
    public static TranslatableText Text(string key)
        => Find(key) ?? throw new KeyNotFoundException($"'{key}' is not a text of {Resource}.");

    /// <summary>The engine text of the key, or null when the resource has no such key (a value shown as is).</summary>
    public static TranslatableText? Find(string key) => _changed.GetValueOrDefault(key) ?? Shipped(key);

    /// <summary>The engine text of the key with its placeholders {0}, {1},... filled, in each language (numbers in the invariant culture).</summary>
    public static TranslatableText Format(string key, params object?[] args) => Format(CultureInfo.InvariantCulture, key, args);

    public static TranslatableText Format(CultureInfo culture, string key, object?[] args)
    {
        try { return Filled(Text(key), culture, args); }
        catch (FormatException) when (_changed.ContainsKey(key)) { return Filled(Shipped(key)!, culture, args); }   // a changed text that cannot be filled
    }

    private static TranslatableText Filled(TranslatableText template, CultureInfo culture, object?[] args)
        => TranslatableText.Of(Languages.Select(lang => (lang, (string?)string.Format(culture, In(template, lang),
            args.Select(a => a is TranslatableText t ? In(t, lang) : a).ToArray()))).ToArray());

    /// <summary>The text in one language (the slug, e.g. <c>fa</c>); when the language is missing, the text <see cref="TranslatableText.Resolve"/>
    /// picks.</summary>
    public static string In(TranslatableText text, string language)
        => text.Texts.TryGetValue(language, out var hit) ? hit : text.Resolve(CultureInfo.InvariantCulture, language);

    /// <summary>The text as the JSON map a definition writes, <c>{ "en":..., "fa":... }</c>.</summary>
    public static JsonObject Json(TranslatableText text)
    {
        var json = new JsonObject();
        foreach (var (lang, value) in text.Texts) json[lang] = value;
        return json;
    }

    private static Resources Load()
    {
        using var stream = typeof(DefaultTexts).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException("The embedded default-texts.json is missing.");
        var root = JsonNode.Parse(stream)!.AsObject();
        JsonNode? Written(JsonNode? text)   // a text two places share is written at one of them, the other says where: "columns.status"
            => text is JsonValue place && place.GetValue<string>().Split('.', 2) is [var group, var key] ? root[group]?[key] : text;
        Dictionary<string, TranslatableText> Group(string name)
        {
            var map = new Dictionary<string, TranslatableText>(StringComparer.Ordinal);
            if (root[name] is JsonObject group)
                foreach (var (key, value) in group)
                    map[key] = TranslatableText.Of(Languages.Select(lang => (lang, (string?)(Written(value)?[lang]?.GetValue<string>()
                        ?? throw new InvalidOperationException($"default-texts.json: {name}.{key} has no '{lang}' text.")))).ToArray());
            return map;
        }
        var icons = root["rowActionIcons"]!.AsObject().ToDictionary(i => i.Key, i => i.Value!.GetValue<string>(), StringComparer.Ordinal);
        var texts = Group("texts");
        foreach (var standard in new[] { Columns, RowActions, States })
            foreach (var (key, text) in Group(standard)) texts.Add($"{standard}.{key}", text);
        var acts = new Dictionary<string, FlowActLook>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, look) in root["flowActs"]!.AsObject())
            acts[key] = new FlowActLook(key, (string)look!["tone"]!, (string?)look["button"] ?? (string)look["tone"]!, look["confirm"] is not null);
        return new Resources(texts, icons, acts);
    }
}
