using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1443: a definition writes a label only where it says something else than its name does. The standard text of a name is the one a grid heads such a column with (<c>columns</c> of
/// <c>default-texts.json</c>): <c>status</c> is "Status", also for a field of a model without a <c>title</c>, a field of a form and a filter without a <c>label</c>. A choice without a text shows
/// the value it holds. The engines are served every text. Pure; tools/unify/model_sections.py holds the same rules.
/// </summary>
public static class StandardTexts
{
    private const string Resource = "PEMS.Definitions.default-texts.json", Title = "title";

    /// <summary>What a name says beside the field it shows: the text of a status is <c>statusText</c>, the project a row points to <c>projectId</c>.</summary>
    private static readonly string[] Endings = ["Text", "Name", "Id", "Label"];

    private static readonly Dictionary<string, (string Fa, string En)> Columns = Load();

    /// <summary>The standard text of a name, however it is spelled (<c>order-no</c>, <c>orderNo</c>, <c>orderNoText</c>); null when there is none.</summary>
    public static JsonObject? Of(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var key = string.Concat(name.Split('-', '_').Select((word, at) => at == 0 ? word : ModelFieldLines.Capital(word)));
        if (Columns.TryGetValue(key, out var text)) return ModelFieldLines.Text(text.Fa, text.En);
        var ending = Endings.FirstOrDefault(e => key.Length > e.Length && key.EndsWith(e, StringComparison.Ordinal));
        return ending is not null && Columns.TryGetValue(key[..^ending.Length], out text) ? ModelFieldLines.Text(text.Fa, text.En) : null;
    }

    /// <summary>Gives the fields of a model the titles they leave to their names, and their choices those they leave to their values.</summary>
    public static void WriteOut(JsonNode? fields)
    {
        foreach (var field in Objects(fields))
        {
            if (!field.ContainsKey(Title) && Of(NameOf(field)) is { } title) field[Title] = title;
            WriteValues(field["choices"], Title);
        }
    }

    /// <summary>Gives the choices without a <paramref name="label"/> the value they hold as their text.</summary>
    public static void WriteValues(JsonNode? choices, string label)
    {
        foreach (var choice in Objects(choices))
            if (!choice.ContainsKey(label) && ValueOf(choice) is { } value) choice[label] = OfValue(value);
    }

    /// <summary>The reverse of <see cref="WriteOut"/> for fields that go back to where <paramref name="before"/> stands: a text that was left out there and is still the standard one is left out again.</summary>
    public static void TakeOut(JsonNode? fields, JsonNode? before)
    {
        TakeOut(fields, before, NameOf, Of);
        var were = Objects(before).Where(f => NameOf(f) is not null).ToLookup(f => NameOf(f)!, StringComparer.Ordinal);
        foreach (var field in Objects(fields))
            if (NameOf(field) is { } name) TakeOut(field["choices"], were[name].FirstOrDefault()?["choices"], ValueOf, OfValue);
    }

    private static void TakeOut(JsonNode? now, JsonNode? before, Func<JsonObject, string?> nameOf, Func<string, JsonObject?> textOf)
    {
        var without = Objects(before).Where(o => !o.ContainsKey(Title)).Select(nameOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var one in Objects(now))
            if (nameOf(one) is { } name && without.Contains(name) && JsonNode.DeepEquals(one[Title], textOf(name))) one.Remove(Title);
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

    private static string? NameOf(JsonObject field) => ModelFieldLines.Str(field["slug"]) ?? ModelFieldLines.Str(field["name"]);

    private static string? ValueOf(JsonObject choice) => ModelFieldLines.Str(choice["value"]);

    private static JsonObject OfValue(string value) => ModelFieldLines.Text(value, value);

    private static Dictionary<string, (string Fa, string En)> Load()
    {
        using var stream = typeof(StandardTexts).Assembly.GetManifestResourceStream(Resource) ?? throw new InvalidOperationException($"{Resource} is not embedded (PEMS.Application.csproj).");
        var texts = JsonNode.Parse(stream)?["columns"] as JsonObject ?? throw new InvalidOperationException($"{Resource} has no columns.");
        return texts.ToDictionary(t => t.Key, t => (ModelFieldLines.Str(t.Value?["fa"]) ?? t.Key, ModelFieldLines.Str(t.Value?["en"]) ?? t.Key), StringComparer.Ordinal);
    }
}
