using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1087: a search of a type of its own. <c>"search": { "type": "Vendor", ... }</c> gives the rows a group of their own in the command palette and answers a form's picker of that type
/// (<c>/SearchApi?type=Vendor</c>). It takes these inputs besides those of <see cref="RecordSearch"/>, all optional:
/// <list type="bullet">
/// <item><c>pick</c>: true = a picker finds the rows for every signed-in user, as a form that asks for one needs it; the model's read right and row access are then not asked, the <c>where</c> stays.</item>
/// <item><c>palette</c>: false = the rows are found by pickers only (a type without a page).</item>
/// <item><c>near</c>: true = when fewer than five rows hold the text, rows that nearly match are found too.</item>
/// <item><c>codes</c>: searched fields whose separators do not count, so PI1001 finds PI-1001.</item>
/// <item><c>meaning</c>: the source type of the knowledge base whose entries stand for these rows: rows near in meaning are found too.</item>
/// <item><c>order</c>: the fields that order rows of the same score (a leading - is descending); the label without it.</item>
/// <item><c>texts</c>: by sub-label field, the shown text of its stored values.</item>
/// <item><c>mark</c>: <c>{ "when": "row.stock &lt;= row.least", "text": { fa, en } }</c>: a word after the sub-label of the rows the condition holds for (SCRUM-1385); not shown to who may not read a field it names.</item>
/// <item><c>url</c> may be a list: the first address whose fields all have a value; and one address may be a field that holds the whole address (<c>"{link}"</c>).</item>
/// </list>
/// A <c>where</c> of a typed search is the where of a record source (<see cref="RecordWhere"/>), without request parameters.
/// </summary>
public sealed record RecordSearchTyped(string Type)
{
    public const int MaxUrls = 5, MaxOrder = 3;
    private static readonly string[] Flags = ["pick", "palette", "near"];
    private static readonly string[] Own = [.. Flags, "codes", "meaning", "order", "texts", "mark"];
    private static readonly Regex Name = new("^[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    private static readonly Regex Slot = new(@"\{([A-Za-z][A-Za-z0-9-]*(?:\.[A-Za-z][A-Za-z0-9-]*)?)\}", RegexOptions.Compiled);

    public bool Pick { get; init; }
    public bool Palette { get; init; } = true;
    public bool Near { get; init; }
    public string? Meaning { get; init; }
    public IReadOnlyList<string> Codes { get; init; } = [];
    public IReadOnlyList<string> Order { get; init; } = [];

    /// <summary>The addresses of the list form of <c>url</c>, or the one address.</summary>
    public IReadOnlyList<string> Urls { get; init; } = [];
    public JsonObject? Texts { get; init; }
    public (string When, JsonNode Text)? Mark { get; init; }

    public static RecordSearchTyped? Parse(JsonObject? search) => EntityJson.Str(search?["type"]) is not { } type ? null : new(type)
    {
        Pick = On(search!["pick"], false),
        Palette = On(search["palette"], true),
        Near = On(search["near"], false),
        Meaning = EntityJson.Str(search["meaning"]),
        Codes = Names(search["codes"]),
        Order = Names(search["order"]),
        Urls = search["url"] is JsonArray ? Names(search["url"]) : EntityJson.Str(search["url"]) is { } url ? [url] : [],
        Texts = search["texts"]?.DeepClone() as JsonObject,
        Mark = search["mark"] is JsonObject mark && EntityJson.Str(mark["when"]) is { } when && mark["text"] is { } text ? (when, text.DeepClone()) : null,
    };

    private static bool On(JsonNode? node, bool otherwise) => node is JsonValue v && v.TryGetValue<bool>(out var on) ? on : otherwise;
    private static List<string> Names(JsonNode? node) => (node as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToList();

    /// <summary>The fields a label template names (<c>"{first-name} {last-name}"</c>, also <c>{lookup.property}</c>); null for a label that is one field.</summary>
    public static IReadOnlyList<string>? LabelTemplate(string? label)
        => label is not null && Slot.Matches(label) is { Count: > 0 } slots ? slots.Select(m => m.Groups[1].Value).ToList() : null;

    /// <summary>The SQL text of a label template: its fields (<paramref name="shown"/> gives their SQL) and the text between them, joined.</summary>
    public static string LabelSql(string template, Func<string, string> shown)
    {
        var parts = new List<string>();
        var at = 0;
        void Text(int to) { if (to > at) parts.Add("N'" + template[at..to].Replace("'", "''", StringComparison.Ordinal) + "'"); }
        foreach (Match slot in Slot.Matches(template)) { Text(slot.Index); parts.Add(shown(slot.Groups[1].Value)); at = slot.Index + slot.Length; }
        Text(template.Length);
        return parts.Count == 1 ? parts[0] : "CONCAT(" + string.Join(", ", parts) + ")";
    }

    /// <summary>A field of the type, or <c>lookup.property</c> of the row one of its lookups points to.</summary>
    public static bool IsField(RecordType type, string name)
        => RecordFields.Of(type, name) is not null || (RecordGridProvider.LabelSort(name) is { } via && RecordFields.Of(type, via.Lookup) is { Type: "lookup" });

    /// <summary>The shown text of the stored values of <c>texts</c>, by field, in the reader's language.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> TextsIn(string language)
        => (Texts ?? []).Where(f => f.Value is JsonObject).ToDictionary(f => f.Key,
            f => (IReadOnlyDictionary<string, object?>)f.Value!.AsObject().ToDictionary(v => v.Key, v => (object?)(EntityJson.Str((v.Value as JsonObject)?[language]) ?? v.Key), StringComparer.OrdinalIgnoreCase), StringComparer.Ordinal);

    /// <summary>The address of a hit: the first one whose fields all have a value; null when none has.</summary>
    public static string? AddressOf(IReadOnlyList<string> urls, int id, IReadOnlyDictionary<string, string> values)
    {
        foreach (var url in urls)
        {
            var fields = RecordSearch.UrlFields(url);
            if (fields.All(f => !string.IsNullOrWhiteSpace(values.GetValueOrDefault(f)))) return RecordSearch.Fill(url, id, values);
        }
        return null;
    }

    /// <summary>Whether the address of the search needs no check of its own form: pickers only and none given, a field that holds the whole address, or a list (each checked here).</summary>
    internal static bool OwnAddress(JsonObject search, RecordType type)
        => EntityJson.Str(search["type"]) is not null
            && (search["url"] is null ? !On(search["palette"], true)
                : search["url"] is JsonArray || EntityJson.Str(search["url"]) is { } one && WholeField(one) is { } field && RecordFields.Of(type, field) is { IsText: true });

    private static string? WholeField(string url) => Slot.Match(url) is { Success: true } slot && slot.Length == url.Length ? slot.Groups[1].Value : null;

    private static bool Address(string? url, RecordType type)
        => url is not null && url.Length <= 300 && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/{", StringComparison.Ordinal) && !url.Contains('\\')
            && RecordSearch.UrlFields(url).All(f => RecordFields.Of(type, f) is not null);

    internal static void Validate(JsonObject search, RecordType type, List<DefinitionFieldError> errors)
    {
        void Wrong(string at, string code, string text) => errors.Add(new("/search/" + at, code, "Def_Err_Type", text));
        if (search["type"] is null)
        {
            foreach (var name in Own.Where(n => search[n] is not null)) Wrong(name, "wrong-type", $"search.{name} is an input of a search with a type.");
            return;
        }
        if (EntityJson.Str(search["type"]) is not { } typeName || !Name.IsMatch(typeName)) Wrong("type", "invalid-name", "search.type is a plain name: letters and digits.");
        foreach (var flag in Flags)
            if (search[flag] is { } node && !(node is JsonValue v && v.TryGetValue<bool>(out _))) Wrong(flag, "wrong-type", $"search.{flag} is true or false.");
        if (search["meaning"] is { } meaning && (EntityJson.Str(meaning) is not { } source || !Name.IsMatch(source))) Wrong("meaning", "invalid-name", "search.meaning is a source type of the knowledge base.");
        var fields = Names(search["fields"]);
        if (search["codes"] is { } codes && (codes is not JsonArray || Names(codes) is not { Count: > 0 } named || !named.All(fields.Contains))) Wrong("codes", "unknown-field", "search.codes lists fields of search.fields.");
        if (search["order"] is { } order && (order is not JsonArray || Names(order) is not { Count: > 0 and <= MaxOrder } by || !by.All(f => RecordFields.Of(type, f.TrimStart('-')) is not null)))
            Wrong("order", "unknown-field", $"search.order lists 1 to {MaxOrder} fields of the record type, a leading - for descending.");
        if (search["url"] is JsonArray urls && (urls.Count is 0 or > MaxUrls || !urls.All(u => Address(EntityJson.Str(u), type))))
            Wrong("url", "wrong-type", $"The list form of search.url is 1 to {MaxUrls} local addresses with {{id}} or a {{field}} of the record type.");
        if (search["mark"] is { } mark) CheckMark(mark, type, errors);
        if (search["texts"] is null) return;
        if (search["texts"] is not JsonObject texts) { Wrong("texts", "wrong-type", "search.texts is an object: a sub-label field to its values, each { fa, en }."); return; }
        var shown = search["subLabel"] is JsonArray ? Names(search["subLabel"]) : [];
        foreach (var (field, values) in texts)
            if (!shown.Contains(field) || values is not JsonObject map || !map.All(v => v.Value is JsonObject t && !string.IsNullOrWhiteSpace(EntityJson.Str(t["fa"])) && !string.IsNullOrWhiteSpace(EntityJson.Str(t["en"]))))
                Wrong("texts/" + field, "wrong-type", "search.texts names a field of the subLabel list and gives each stored value { fa, en }.");
    }

    private static void CheckMark(JsonNode node, RecordType type, List<DefinitionFieldError> errors)
    {
        const string at = "/search/mark";
        if (node is not JsonObject mark || mark.Any(p => p.Key is not ("when" or "text")) || EntityJson.Str(mark["when"]) is not { } when) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "search.mark is { when, text }: an expression over row and its word.")); return; }
        DataSourceDefinitionKind.CheckLabel(mark["text"], at + "/text", errors);
        try { RecordOrderBy.Value(type, when, new HashSet<string>()); }
        catch (Exception ex) when (ex is GridQueryException or PEMS.Application.Expressions.ExpressionException) { errors.Add(new(at + "/when", "invalid", "Def_Err_Expression", ex.Message)); }
    }

    internal static void CheckWhere(JsonObject where, RecordType type, List<DefinitionFieldError> errors)
    {
        if (!RecordWhere.IsWhere(where, requireEntry: true) || EntityFilters.HasParam(where)) { errors.Add(new("/search/where", "wrong-type", "Def_Err_Type", "search.where of a typed search is the where of a record source, without request parameters.")); return; }
        foreach (var name in RecordWhere.FieldNames(where).Distinct(StringComparer.Ordinal))
            if (RecordFields.Of(type, name) is null) errors.Add(new($"/search/where/{name}", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a field of the record type."));
    }
}
