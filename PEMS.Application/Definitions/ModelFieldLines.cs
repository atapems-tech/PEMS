using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1328: what the fields of a model already say about a line of its sections (<see cref="ModelSections"/>): a column of a list, a field of a detail page or of a form, a button, a column of an
/// export. A line is the name alone, or an object with what differs from the default of that name; a property written as null takes the default away. tools/unify/model_sections.py holds the same rules.
/// </summary>
public sealed class ModelFieldLines
{
    public const string DetailsSuffix = PageDetails.Suffix;

    /// <summary>The property of a line of a form: the slug of the field of the model it fills.</summary>
    public const string Fills = "field";

    private static readonly Dictionary<string, string> ShownAs = new(StringComparer.Ordinal)
        { ["number"] = "number", ["decimal"] = "number", ["date"] = "date", ["datetime"] = "datetime", ["bool"] = "bool" };

    private static readonly Dictionary<string, string> InputOf = new(StringComparer.Ordinal)
    {
        ["number"] = "number", ["decimal"] = "number", ["date"] = "date", ["datetime"] = "dateTime", ["bool"] = "checkbox", ["lookup"] = "select", ["choice"] = "select", ["user"] = "select",
    };

    /// <summary>The columns every table has that a page may show, by the name of a record type and of a model.</summary>
    public static readonly IReadOnlyDictionary<string, (string Fa, string En, string Type)> SystemColumns = new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
    {
        ["isActive"] = ("فعال", "Active", "bool"), ["is-active"] = ("فعال", "Active", "bool"),
        ["createdAt"] = ("تاریخ ثبت", "Created on", "datetime"), ["created-at"] = ("تاریخ ثبت", "Created on", "datetime"),
        ["updatedAt"] = ("تاریخ ویرایش", "Updated on", "datetime"), ["updated-at"] = ("تاریخ ویرایش", "Updated on", "datetime"),
    };

    private readonly Dictionary<string, JsonObject> _fields = new(StringComparer.Ordinal);
    private readonly bool _slugs;
    private readonly string _record;

    public ModelFieldLines(JsonObject payload)
    {
        var head = payload[DefinitionSections.Model] as JsonObject;
        var origin = head?["origin"] as JsonObject;
        _slugs = Str(origin?["kind"]) != "record-type";
        _record = !_slugs && Str(origin?["key"]) is { } old ? old : Str(head?["module"]) is { } module && Str(head?["slug"]) is { } slug ? module + "." + slug : "";
        foreach (var field in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>())
            if ((Str(field["slug"]) ?? Str(field["name"])) is { } name) _fields[name] = field;
    }

    public static JsonObject Text(string fa, string en) => new() { ["fa"] = fa, ["en"] = en };

    public static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    /// <summary>What is written wins over the default, property by property; null takes a default away.</summary>
    public static JsonObject Over(JsonObject defaults, IEnumerable<KeyValuePair<string, JsonNode?>> written)
    {
        foreach (var (name, value) in written) defaults[name] = value?.DeepClone();
        foreach (var name in defaults.Where(p => p.Value is null).Select(p => p.Key).ToList()) defaults.Remove(name);
        return defaults;
    }

    /// <summary>The written lines, each a name or an object with what differs from the default of its name (its property <paramref name="name"/>).</summary>
    public static JsonArray Lines(JsonNode? written, Func<string?, JsonObject> defaultOf, string name)
        => new((written as JsonArray ?? throw new FormatException($"The lines are a list of names or objects with '{name}'.")).Select(line => (JsonNode?)Line(line, defaultOf, name)).ToArray());

    private static JsonObject Line(JsonNode? line, Func<string?, JsonObject> defaultOf, string name) => line switch
    {
        JsonObject o => Over(defaultOf(Str(o[name])), o),
        _ when Str(line) is { } alone => Over(defaultOf(alone), []),
        _ => throw new FormatException($"A line is a name or an object with '{name}'."),
    };

    /// <summary>
    /// SCRUM-1429: a line of a form: a name, an object with what differs from its default, or an object that says in <c>field</c> which field of the model it fills under a name of its own
    /// (<see cref="Filled"/>). With <paramref name="requiredText"/> (<c>requiredText</c> of the form) a required field without messages of its own says it, with its label in place of <c>{label}</c>.
    /// </summary>
    public JsonObject FormLine(JsonNode? written, JsonObject? requiredText)
    {
        var line = written is JsonObject o && Str(o[Fills]) is { } slug
            ? Over(FormField(slug), o.Where(p => p.Key != Fills).Prepend(KeyValuePair.Create("name", (JsonNode?)Filled(slug))))
            : Line(written, FormField, "name");
        if (requiredText is not null && IsTrue(line["required"]) && line["messages"] is null && line["label"] is JsonObject label)
            line["messages"] = new JsonObject
            {
                ["required"] = new JsonObject(requiredText.Select(t => KeyValuePair.Create(t.Key, (JsonNode?)Str(t.Value)?.Replace("{label}", Str(label[t.Key]), StringComparison.Ordinal)))),
            };
        return line;
    }

    /// <summary>The name of the form field that fills a field of the model: <c>issueDate</c> of <c>issue-date</c>; a lookup is filled by an id (<c>supplierId</c> of <c>supplier</c>).</summary>
    public string Filled(string slug)
        => string.Concat(slug.Split('-').Select((word, at) => at == 0 ? word : Capital(word))) + (Str(_fields.GetValueOrDefault(slug)?["type"]) == "lookup" ? "Id" : "");

    internal static string Capital(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    /// <summary>What a source over the rows of the model asks when it says nothing else: the model, and for its rows every field.</summary>
    public JsonObject Asked(string? provider)
    {
        var asked = new JsonObject();
        if (_record.Length == 0 || provider != "record" && provider?.StartsWith("record-", StringComparison.Ordinal) != true) return asked;
        asked["recordType"] = _record;
        if (provider == "record") asked["fields"] = new JsonArray(_fields.Keys.Append(_slugs ? "is-active" : "isActive").Select(n => (JsonNode?)n).ToArray());
        return asked;
    }

    /// <summary>The model as an action names it; nothing in a container that is no model.</summary>
    public JsonObject Named() => _record.Length == 0 ? [] : new() { ["recordType"] = _record };

    // how a page shows a name: the title of its field, the type of its value, and whether it is long; the text of a lookup is headed by the lookup field
    private (JsonNode? Title, string? Type, bool Long) Shown(string? name, IReadOnlyDictionary<string, string> names)
    {
        if (name is null) return default;
        var second = names.GetValueOrDefault(name);
        if ((_fields.GetValueOrDefault(name) ?? (second is null ? null : _fields.GetValueOrDefault(second))) is { } field)
            return (field["title"]?.DeepClone(), ShownAs.GetValueOrDefault(Str(field["type"]) ?? ""), IsTrue(field["multiline"]));
        return SystemColumns.TryGetValue(second ?? name, out var s) ? (Text(s.Fa, s.En), s.Type, false) : default;
    }

    /// <summary>A column of a list; the grid heads a system column itself.</summary>
    public JsonObject ListColumn(string? name, IReadOnlyDictionary<string, string> names, JsonNode? width)
    {
        var (title, type, _) = Shown(name, names);
        return new() { ["key"] = name, ["header"] = name is not null && SystemColumns.ContainsKey(name) ? null : title, ["type"] = type, ["width"] = width?.DeepClone() };
    }

    public JsonObject DetailField(string? name, IReadOnlyDictionary<string, string> names)
    {
        var (title, type, wide) = Shown(name, names);
        return new() { ["key"] = name, ["label"] = title, ["type"] = type, ["wide"] = wide ? true : null };
    }

    public JsonObject ExportColumn(string? name, IReadOnlyDictionary<string, string> names) => new() { ["field"] = name, ["header"] = Shown(name, names).Title };

    public JsonObject FormField(string? name)
    {
        if (name is null || _fields.GetValueOrDefault(name) is not { } f) return new() { ["name"] = name, ["kind"] = "text" };
        var type = Str(f["type"]) ?? "text";
        var listed = f["choices"] is JsonArray { Count: > 0 };   // SCRUM-1420: a field with its own choices offers them (m.x.f.options)
        var wide = type == "text" && !listed && IsTrue(f["multiline"]);
        var choices = listed ? $"{_record}.{name}" : type switch { "lookup" => Str(f["target"]), "choice" => Str(f["list"]), _ => null };
        if (ModelTargets.IsPlatform(choices)) choices = null;
        return new()
        {
            ["name"] = name, ["label"] = f["title"]?.DeepClone(), ["kind"] = listed ? "select" : wide ? "textarea" : InputOf.GetValueOrDefault(type, "text"), ["span"] = wide ? 2 : null,
            ["optionsFrom"] = choices is null ? null : choices + (choices.Contains('.', StringComparison.Ordinal) ? ".options" : "-options"), ["required"] = IsTrue(f["required"]) ? true : null,
            ["maxLength"] = f["maxLength"]?.DeepClone(), ["min"] = f["min"]?.DeepClone(), ["max"] = f["max"]?.DeepClone(),
        };
    }

    /// <summary>A button of a row of the list <paramref name="list"/>; a name of its own is a link unless it says post.</summary>
    public static JsonObject Button(string? name, string list) => name switch
    {
        "open" => new() { ["key"] = name, ["url"] = $"/p/{list}{DetailsSuffix}?id={{id}}", ["method"] = "get" },
        "edit" => new() { ["key"] = name, ["url"] = $"/f/{list}/{{id}}", ["method"] = "get" },
        "toggle" => new() { ["key"] = name, ["url"] = $"/a/{list}-toggle", ["method"] = "post", ["confirm"] = Text("وضعیت تغییر کند؟", "Change the status?") },
        "delete" => new() { ["key"] = name, ["url"] = $"/a/{list}-delete", ["method"] = "post", ["tone"] = "danger" },
        _ => new() { ["key"] = name, ["method"] = "get" },
    };

    private static bool IsTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;
}
