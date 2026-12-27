using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// what the fields of a model already say about a line of its sections (<see cref="ModelSections"/>): a column of a list, a field of a detail page or of a
/// form, a button, a column of an export. A line is the name alone, or an object with what differs from the default of that name; a property written as null
/// takes the default away. A name that is no field of the model has the standard text of its name (<see cref="StandardTexts"/>). tools/unify/model_sections.py
/// holds the same rules.
/// </summary>
public sealed class ModelFieldLines
{
    public const string DetailsSuffix = PageDetails.Suffix;

    /// <summary>The property of a line of a form: the slug of the field of the model it fills; and of a column of a part (<see cref="PartColumn"/>): the name
    /// whose title and type it takes.</summary>
    public const string Fills = "field";

    private const string Record = "id";

    private static readonly Dictionary<string, string> ShownAs = new(StringComparer.Ordinal)
        { ["number"] = "number", ["decimal"] = "number", ["date"] = "date", ["datetime"] = "datetime", ["bool"] = "bool" };

    private static readonly Dictionary<string, string> InputOf = new(StringComparer.Ordinal)
    {
        ["number"] = "number", ["decimal"] = "number", ["date"] = "date", ["datetime"] = "dateTime", ["bool"] = "checkbox", ["lookup"] = "select",
            ["choice"] = "select", ["user"] = "select",
    };

    /// <summary>The type a page shows a value of a field of this type as; null for a plain text.</summary>
    public static string? ShownType(string? type) => ShownAs.GetValueOrDefault(type ?? "");

    /// <summary>The input a form gives a field of this type.</summary>
    public static string InputType(string? type) => InputOf.GetValueOrDefault(type ?? "", "text");

    /// <summary>What a list asks before it switches a row on or off.</summary>
    public static JsonObject ToggleQuestion() => Text("وضعیت تغییر کند؟", "Change the status?");

    /// <summary>The words of the way back from a record.</summary>
    public static JsonObject BackToList() => Text("بازگشت به فهرست", "Back to the list");

    /// <summary>The columns every table has that a page may show, by the name of a record type and of a model.</summary>
    public static readonly IReadOnlyDictionary<string, (string Fa, string En, string Type)> SystemColumns =
        new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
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
        _slugs = Word(origin?["kind"]) != "record-type";
        _record = !_slugs && Word(origin?["key"]) is { } old ? old : Word(head?["module"]) is { } module && Word(head?["slug"]) is { } slug
            ? module + "." + slug : "";
        foreach (var field in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>())
            if ((Word(field["slug"]) ?? Word(field["name"])) is { } name) _fields[name] = field;
    }

    public static JsonObject Text(string fa, string en) => new() { ["fa"] = fa, ["en"] = en };


    /// <summary>What is written wins over the default, property by property; null takes a default away.</summary>
    public static JsonObject Over(JsonObject defaults, IEnumerable<KeyValuePair<string, JsonNode?>> written)
    {
        foreach (var (name, value) in written) defaults[name] = value?.DeepClone();
        foreach (var name in defaults.Where(p => p.Value is null).Select(p => p.Key).ToList()) defaults.Remove(name);
        return defaults;
    }

    /// <summary>The written lines, each a name or an object with what differs from the default of its name (its property <paramref name="name"/>).</summary>
    public static JsonArray Lines(JsonNode? written, Func<string?, JsonObject> defaultOf, string name)
        => new((written as JsonArray ?? throw new FormatException($"The lines are a list of names or objects with '{name}'."))
            .Select(line => (JsonNode?)Line(line, defaultOf, name)).ToArray());

    private static JsonObject Line(JsonNode? line, Func<string?, JsonObject> defaultOf, string name) => line switch
    {
        JsonObject o => OwnChoices(Over(defaultOf(Word(o[name])), o), o),
        _ when Word(line) is { } alone => Over(defaultOf(alone), []),
        _ => throw new FormatException($"A line is a name or an object with '{name}'."),
    };

    private static readonly HashSet<string> Choosing = new(["select", "radio", "multiSelect"], StringComparer.OrdinalIgnoreCase);

    /// <summary>A line that says where its choices come from, or that offers none (a number, a file), leaves out the list its field of the model gives; a
    /// multiSelect that searches keeps it, for the names of what is chosen.</summary>
    private static JsonObject OwnChoices(JsonObject line, JsonObject written)
    {
        var kind = Word(line["kind"]) ?? "";
        var own = written["options"] is not null || written["optionsSource"] is not null || !Choosing.Contains(kind)
            || (written["searchSource"] is not null && !string.Equals(kind, "multiSelect", StringComparison.OrdinalIgnoreCase));
        if (own && !written.ContainsKey("optionsFrom")) line.Remove("optionsFrom");
        return line;
    }

    /// <summary>
    /// a line of a form: a name, an object with what differs from its default, or an object that says in <c>field</c> which field of the model it fills under a
    /// name of its own (<see cref="Filled"/>). With <paramref name="requiredText"/> (<c>requiredText</c> of the form) a required field without messages of its
    /// own says it, with its label in place of <c>{label}</c>.
    /// </summary>
    public JsonObject FormLine(JsonNode? written, JsonObject? requiredText)
    {
        if (Word(written) == Record && !_fields.ContainsKey(Record)) return RecordLine(Record);
        var line = written is JsonObject o && Word(o[Fills]) is { } slug
            ? OwnChoices(Over(FormField(slug), o.Where(p => p.Key != Fills).Prepend(KeyValuePair.Create("name", (JsonNode?)Filled(slug)))), o)
            : Line(written, FormField, "name");
        if (requiredText is not null && IsTrue(line["required"]) && line["messages"] is null && line["label"] is JsonObject label)
            line["messages"] = new JsonObject
            {
                ["required"] = new JsonObject(requiredText.Select(t => KeyValuePair.Create(t.Key,
                    (JsonNode?)Word(t.Value)?.Replace("{label}", Word(label[t.Key]), StringComparison.Ordinal)))),
            };
        StandardTexts.WriteValues(line["options"], "label");
        return line;
    }

    /// <summary>The line <c>id</c> alone: the record the form works on. It comes with the address of the form, so nobody sees it or fills it in.</summary>
    public static JsonObject RecordLine(string name)
        => new() { ["name"] = name, ["label"] = new JsonObject { ["en"] = "Record", ["fa"] = "رکورد" }, ["kind"] = "number", ["required"] = true,
        ["hidden"] = true };

    /// <summary>The name of the form field that fills a field of the model: <c>issueDate</c> of <c>issue-date</c>; a lookup is filled by an id
    /// (<c>supplierId</c> of <c>supplier</c>).</summary>
    public string Filled(string slug)
        => string.Concat(slug.Split('-').Select((word, at) => at == 0 ? word : Capital(word)))
            + (Word(_fields.GetValueOrDefault(slug)?["type"]) == "lookup" ? "Id" : "");

    /// <summary>
    /// the field of <paramref name="record"/> a name in camel case stands for: <c>issueDate</c> is <c>issue-date</c>, and <c>supplierId</c> is the lookup
    /// <c>supplier</c> when the record is this model (<see cref="Filled"/> the other way round). A record type from before the models keeps its own names.
    /// </summary>
    private string SlugOf(string name, string? record)
    {
        var own = record == _record;
        if (!name.Any(char.IsUpper) || record?.Contains('.', StringComparison.Ordinal) != true || own && !_slugs) return name;
        var slug = string.Concat(name.Select(c => char.IsUpper(c) ? "-" + char.ToLowerInvariant(c) : c.ToString()));
        return own && !_fields.ContainsKey(slug) && slug.EndsWith("-id", StringComparison.Ordinal)
            && Word(_fields.GetValueOrDefault(slug[..^3])?["type"]) == "lookup" ? slug[..^3] : slug;
    }

    /// <summary>Writes out the <c>map</c> of a write that is a list of names (<see cref="NameList"/>).</summary>
    public void WriteMap(JsonObject? write)
    {
        if (write?["map"] is JsonArray names && NameList(names, n => SlugOf(n, Word(write["recordType"]) ?? _record)) is { } map) write["map"] = map;
    }

    /// <summary>The same for every write of an entry as it is stored, for the designer that adds a field to it or takes one away.</summary>
    public void WriteMaps(JsonNode? entry)
    {
        WriteMap(entry as JsonObject);
        foreach (var part in entry is JsonObject parts ? parts.Select(p => p.Value) : entry as JsonArray ?? []) WriteMaps(part);
    }

    /// <summary>Writes out what a source reads: a name in camel case in <c>fields</c> reads its field under that name (<c>as</c>), and <c>as</c>
    /// itself and the <c>columns</c> of a join or a union may be a list of names.</summary>
    public void WriteNames(JsonObject asked, string? provider)
    {
        if (asked["as"] is JsonArray names && NameList(names, n => SlugOf(n, Word(asked["recordType"]))) is { } seconds) asked["as"] = seconds;
        if (provider == "record" && asked["fields"] is JsonArray fields)
        {
            var read = new JsonArray();
            var places = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var line in fields.Select(f => f?.DeepClone()))
            {
                if ((Word(line) ?? Word((line as JsonObject)?["name"])) is not { } name) { read.Add(line); continue; }
                var slug = SlugOf(name, Word(asked["recordType"]));
                if (slug != name && (asked["as"] ??= new JsonObject()) is JsonObject second) second[name] ??= slug;
                JsonNode field = line is JsonObject said ? Over([], said.Append(KeyValuePair.Create("name", (JsonNode?)slug))) : slug;
                if (places.TryAdd(slug, read.Count)) read.Add(field);
                else if (field is not JsonObject) read[places[slug]] = field;   // read twice: a plain name wins over one that says it is hidden
            }
            asked["fields"] = read;
        }
        foreach (var stage in (asked["stages"] as JsonArray ?? []).OfType<JsonObject>())
            if ((stage["join"] ?? stage["union"]) is JsonObject other && other["columns"] is JsonArray taken && NameList(taken, n => n) is { } columns)
                other["columns"] = columns;
    }

    // a list in place of an object of names: each name with what it stands for, and an object among them for those that say something else; null when it is
    // no such list
    private static JsonObject? NameList(JsonArray written, Func<string, string> standsFor)
    {
        var all = new JsonObject();
        foreach (var item in written)
        {
            if (item is JsonObject others) foreach (var (name, value) in others) all[name] = value?.DeepClone();
            else if (Word(item) is { } alone) all[alone] = standsFor(alone);
            else return null;
        }
        return all;
    }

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

    /// <summary>The names besides the fields that the rows of a source give when they are rows of the model (<see cref="NamesOf"/>); null when they are
    /// not.</summary>
    public IReadOnlyDictionary<string, string>? NamesOfOwn(JsonObject? asked) => asked is not null && _record.Length > 0
        && Word(asked["recordType"]) == _record ? NamesOf(asked) : null;

    /// <summary>The names a source gives besides the fields, each with its field: the text of a lookup, a second name of a field.</summary>
    public static IReadOnlyDictionary<string, string> NamesOf(JsonObject asked)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var lookup in (asked["lookups"] as JsonArray ?? []).OfType<JsonObject>())
            if (Word(lookup["name"]) is { } name && Word(lookup["field"]) is { } field) names[name] = field;
        foreach (var (name, field) in asked["as"] as JsonObject ?? new JsonObject())
            if (Word(field) is { } of) names[name] = of;
        return names;
    }

    /// <summary>The model as an action names it; nothing in a container that is no model.</summary>
    public JsonObject Named() => _record.Length == 0 ? [] : new() { ["recordType"] = _record };

    // how a page shows a name: the title of its field, the type of its value, and whether it is long; the text of a lookup is headed by the lookup field
    private (JsonNode? Title, string? Type, bool Long) Shown(string? name, IReadOnlyDictionary<string, string> names)
    {
        if (name is null) return default;
        var second = names.GetValueOrDefault(name);
        var slug = second is null || _fields.ContainsKey(name) ? name : second;
        if (_fields.GetValueOrDefault(slug) is { } field)
            return (TitleOf(slug, field), ShownType(Word(field["type"])), IsTrue(field["multiline"]));
        return SystemColumns.TryGetValue(second ?? name, out var s) ? (Text(s.Fa, s.En), s.Type, false) : default;
    }

    /// <summary>The title of a field: its own, else the standard text of its name.</summary>
    public static JsonNode? TitleOf(string slug, JsonObject field) => field.ContainsKey("title") ? field["title"]?.DeepClone() : StandardTexts.Of(slug);

    /// <summary>
    /// a column of a table that stands among other parts of a page. Written as a name, or as an object that names it in <c>field</c>, it takes the title and
    /// the type of the field when the rows are the model's (<paramref name="names"/>, <see cref="NamesOfOwn"/>), else the standard text of the name; an object
    /// with its <c>key</c> is a column as it is. One with <c>actions</c> and no <c>key</c> is the column of the buttons of a row.
    /// </summary>
    public JsonNode? PartColumn(JsonNode? written, IReadOnlyDictionary<string, string>? names)
    {
        var line = written as JsonObject;
        if (line?["actions"] is JsonArray && !line.ContainsKey("key")) return Over(ButtonsColumn(null, null), line);
        if ((line is null ? Word(written) : line.ContainsKey("key") ? null : Word(line[Fills])) is not { } name) return written?.DeepClone();
        var column = names is null ? new JsonObject { ["key"] = name } : ListColumn(name, names, null);
        if (column["header"] is null && !SystemColumns.ContainsKey(name)) column["header"] = StandardTexts.Of(name);
        return Over(column, line?.Where(p => p.Key != Fills) ?? []);
    }

    /// <summary>The column of the buttons of a row: nothing to sort or filter.</summary>
    public static JsonObject ButtonsColumn(JsonNode? width, JsonArray? buttons)
        => new() { ["key"] = "_actions", ["type"] = "actions", ["width"] = width?.DeepClone(), ["sortable"] = false, ["filterable"] = false,
            ["actions"] = buttons };

    /// <summary>A line that is only labelled: a field of the arguments of a page.</summary>
    public JsonObject Labelled(string? name, IReadOnlyDictionary<string, string> names)
        => new() { ["key"] = name, ["label"] = Shown(name, names).Title ?? StandardTexts.Of(name) };

    /// <summary>A filter of a page, with the standard text of its name.</summary>
    public static JsonObject Filter(string? name) => new() { ["name"] = name, ["label"] = StandardTexts.Of(name) };

    /// <summary>A column of a list; the grid heads a system column itself.</summary>
    public JsonObject ListColumn(string? name, IReadOnlyDictionary<string, string> names, JsonNode? width)
    {
        var (title, type, _) = Shown(name, names);
        return new() { ["key"] = name, ["header"] = name is not null && SystemColumns.ContainsKey(name) ? null
            : title, ["type"] = type, ["width"] = width?.DeepClone() };
    }

    public JsonObject DetailField(string? name, IReadOnlyDictionary<string, string> names)
    {
        var (title, type, wide) = Shown(name, names);
        return new() { ["key"] = name, ["label"] = title ?? StandardTexts.Of(name), ["type"] = type, ["wide"] = wide ? true : null };
    }

    public JsonObject ExportColumn(string? name, IReadOnlyDictionary<string, string> names)
        => new() { ["field"] = name, ["header"] = Shown(name, names).Title };

    public JsonObject FormField(string? name)
    {
        if (name is null || _fields.GetValueOrDefault(name) is not { } f)
            return new() { ["name"] = name, ["label"] = StandardTexts.Of(name), ["kind"] = "text" };
        var type = Word(f["type"]) ?? "text";
        var listed = f["choices"] is JsonArray { Count: > 0 } or JsonValue;   // a field with choices offers them (m.x.f.options)
        var wide = type == "text" && !listed && IsTrue(f["multiline"]);
        var choices = listed ? $"{_record}.{name}" : type switch { "lookup" => Word(f["target"]), "choice" => Word(f["list"]), _ => null };
        if (ModelTargets.IsPlatform(choices)) choices = null;
        return new()
        {
            ["name"] = name, ["label"] = TitleOf(name, f), ["kind"] = listed ? "select" : wide ? "textarea" : InputType(type), ["span"] = wide ? 2 : null,
            ["optionsFrom"] = choices is null ? null
                : choices + (choices.Contains('.', StringComparison.Ordinal) ? ".options" : "-options"), ["required"] = IsTrue(f["required"]) ? true : null,
            ["maxLength"] = f["maxLength"]?.DeepClone(), ["min"] = f["min"]?.DeepClone(), ["max"] = f["max"]?.DeepClone(),
        };
    }

    /// <summary>A button of a row of the list <paramref name="list"/>; a name of its own is a link unless it says post.</summary>
    public static JsonObject Button(string? name, string list) => name switch
    {
        "open" => new() { ["key"] = name, ["url"] = $"/p/{list}{DetailsSuffix}?id={{id}}", ["method"] = "get" },
        "edit" => new() { ["key"] = name, ["url"] = $"/f/{list}/{{id}}", ["method"] = "get" },
        "toggle" => new() { ["key"] = name, ["url"] = $"/a/{list}-toggle", ["method"] = "post", ["confirm"] = ToggleQuestion() },
        "delete" => new() { ["key"] = name, ["url"] = $"/a/{list}-delete", ["method"] = "post", ["tone"] = "danger" },
        _ => new() { ["key"] = name, ["method"] = "get" },
    };

    private static bool IsTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;
}
