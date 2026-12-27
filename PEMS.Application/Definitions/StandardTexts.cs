using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Definitions;

/// <summary>
/// a definition writes a label only where it says something else than its name does. The standard text of a name is the one a grid heads such a column with
/// (<c>columns</c> of <c>default-texts.json</c>): <c>status</c> is "Status", also for a field of a model without a <c>title</c>, a field of a form and a filter
/// without a <c>label</c>. A choice without a text shows the value it holds. A field of a model that names no type is a text, and a decimal without a size has
/// the size of its column. The engines are served all of it. Pure; tools/unify/model_sections.py holds the same rules.
/// </summary>
public static class StandardTexts
{
    private const string Title = "title";

    /// <summary>What a name says beside the field it shows: the text of a status is <c>statusText</c>, the project a row points to <c>projectId</c>.</summary>
    private static readonly string[] Endings = ["Text", "Name", "Id", "Label"];

    /// <summary>The standard text of a name, however it is spelled (<c>order-no</c>, <c>orderNo</c>, <c>orderNoText</c>); null when there is none.</summary>
    public static JsonObject? Of(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var key = string.Concat(name.Split('-', '_').Select((word, at) => at == 0 ? word : ModelFieldLines.Capital(word)));
        var ending = Endings.FirstOrDefault(e => key.Length > e.Length && key.EndsWith(e, StringComparison.Ordinal));
        return (DefaultTexts.ColumnHeader(key, null) ?? (ending is null ? null : DefaultTexts.ColumnHeader(key[..^ending.Length], null))) is { } text
            ? ModelFieldLines.Text(DefaultTexts.In(text, "fa"), DefaultTexts.In(text, "en")) : null;
    }

    /// <summary>Gives the fields of a model the titles they leave to their names, the type and size they leave out, and their choices the titles they leave to
    /// their values.</summary>
    public static void WriteOut(JsonNode? fields)
    {
        foreach (var field in Objects(fields))
        {
            if (!field.ContainsKey(Title) && Of(NameOf(field)) is { } title) field[Title] = title;
            foreach (var (name, value) in Unsaid(field))
                if (!field.ContainsKey(name)) field[name] = value;
            WriteValues(field["choices"], Title);
        }
    }

    /// <summary>Gives the choices without a <paramref name="label"/> the value they hold as their text.</summary>
    public static void WriteValues(JsonNode? choices, string label)
    {
        foreach (var choice in Objects(choices))
            if (!choice.ContainsKey(label) && ValueOf(choice) is { } value) choice[label] = OfValue(value);
    }

    /// <summary>The reverse of <see cref="WriteOut"/> for fields that go back to where <paramref name="before"/> stands: what was left out there and is still
    /// the default is left out again.</summary>
    public static void TakeOut(JsonNode? fields, JsonNode? before)
    {
        TakeOut(fields, before, NameOf, Of);
        var were = Objects(before).Where(f => NameOf(f) is not null).ToLookup(f => NameOf(f)!, StringComparer.Ordinal);
        foreach (var field in Objects(fields))
            if (NameOf(field) is { } name && were[name].FirstOrDefault() is { } was)
            {
                TakeOut(field["choices"], was["choices"], ValueOf, OfValue);
                foreach (var (property, value) in Unsaid(field))
                    if (!was.ContainsKey(property) && JsonNode.DeepEquals(field[property], value)) field.Remove(property);
            }
    }

    private static void TakeOut(JsonNode? now, JsonNode? before, Func<JsonObject, string?> nameOf, Func<string, JsonObject?> textOf)
    {
        var without = Objects(before).Where(o => !o.ContainsKey(Title)).Select(nameOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var one in Objects(now))
            if (nameOf(one) is { } name && without.Contains(name) && JsonNode.DeepEquals(one[Title], textOf(name))) one.Remove(Title);
    }

    /// <summary>What a field of a model is when it does not say it (a field of an older model, with a <c>name</c>, always does): a text, and a decimal as its
    /// column is made (<c>RecordField</c>).</summary>
    private static (string Name, JsonNode? Value)[] Unsaid(JsonObject field)
    {
        if (field["slug"] is null) return [];
        return Word(field["type"]) switch
        {
            null or "text" => [("type", "text")],
            "decimal" => [("precision", 18), ("scale", 2)],
            _ => [],
        };
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

    private static string? NameOf(JsonObject field) => Word(field["slug"]) ?? Word(field["name"]);

    private static string? ValueOf(JsonObject choice) => Word(choice["value"]);

    private static JsonObject OfValue(string value) => ModelFieldLines.Text(value, value);
}
