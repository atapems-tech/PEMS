using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What the fields of a model already say about a line of its sections (<see cref="ModelSections"/>): a column of a list, a field of a detail page or
/// of a form, a button, a column of an export.</summary>
public sealed class ModelFieldLines
{
    public const string DetailsSuffix = PageDetails.Suffix;

    /// <summary>The property of a line of a form: the slug of the field of the model it fills; and of a column of a part (<see cref="PartColumn"/>): the name
    /// whose title and type it takes.</summary>
    public const string Fills = "field";

    private const string Record = "id";

    private static readonly Dictionary<string, string> ShownAs = new(StringComparer.Ordinal)
        { ["number"] = "number", ["decimal"] = "number", ["date"] = "date", ["datetime"] = "datetime", ["bool"] = "bool" };

    /// <summary>The type a page shows a value of a field of this type as; null for a plain text.</summary>
    public static string? ShownType(string? type) => ShownAs.GetValueOrDefault(type ?? "");

    /// <summary>The columns every table has that a page may show, by the name of a model.</summary>
    public static readonly IReadOnlyDictionary<string, (string Fa, string En, string Type)> SystemColumns =
        new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
    {
        ["isActive"] = OfTable("isActive", "bool"), ["is-active"] = OfTable("isActive", "bool"),
        ["createdAt"] = OfTable("createdAt", "datetime"), ["created-at"] = OfTable("createdAt", "datetime"),
        ["updatedAt"] = OfTable("updatedAt", "datetime"), ["updated-at"] = OfTable("updatedAt", "datetime"),
    };

    private static (string Fa, string En, string Type) OfTable(string name, string type)
        => Shipped("page." + name) is var text ? (Str(text["fa"])!, Str(text["en"])!, type) : default;

    private readonly Dictionary<string, JsonObject> _fields = new(StringComparer.Ordinal);
    private readonly string _record;

    public ModelFieldLines(JsonObject payload)
    {
        var head = payload[DefinitionSections.Model] as JsonObject;
        _record = Word(head?["module"]) is { } module && Word(head?["slug"]) is { } slug
            ? module + "." + slug : "";
        foreach (var field in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>())
            if ((Word(field["slug"]) ?? Word(field["name"])) is { } name) _fields[name] = field;
    }

    /// <summary>The address of the model (module.slug); null in a container that is no model.</summary>
    public string? Model => _record.Length == 0 ? null : _record;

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

    private static JsonObject OwnChoices(JsonObject line, JsonObject written)
    {
        var kind = Word(line["kind"]) ?? "";
        var own = written["options"] is not null || written["optionsSource"] is not null || written["kind"] is not null && !Choosing.Contains(kind)
            || (written["searchSource"] is not null && !string.Equals(kind, "multiSelect", StringComparison.OrdinalIgnoreCase));
        if (own && !written.ContainsKey("optionsFrom")) line.Remove("optionsFrom");
        return line;
    }

    /// <summary>A line of a form: a name, an object with what differs from its default, or an object that says in <c>field</c> which field of the model it
    /// fills under a name of its own (<see cref="Filled"/>).</summary>
    public JsonObject FormLine(JsonNode? written, JsonObject? requiredText, bool ofModel = false)
    {
        if (Word(written) == Record && !_fields.ContainsKey(Record)) return RecordLine(Record);
        ofModel &= (written as JsonObject)?["optionsFrom"] is null;   // a line that names its choices is chosen, also a user
        var line = written is JsonObject o && Word(o[Fills]) is { } slug
            ? OwnChoices(Over(FormField(slug, ofModel), o.Where(p => p.Key != Fills).Prepend(KeyValuePair.Create("name", (JsonNode?)Filled(slug)))), o)
            : Line(written, name => FormField(name, ofModel), "name");
        if (On(line["hidden"]) && line["label"] is null) line["label"] = new JsonObject { ["fa"] = Word(line["name"]), ["en"] = Word(line["name"]) };   // nobody sees it
        if (requiredText is not null && On(line["required"]) && line["messages"] is null && line["label"] is JsonObject label)
            line["messages"] = new JsonObject
            {
                ["required"] = new JsonObject(requiredText.Select(t => KeyValuePair.Create(t.Key,
                    (JsonNode?)Word(t.Value)?.Replace("{label}", Word(label[t.Key]), StringComparison.Ordinal)))),
            };
        StandardTexts.WriteValues(line["options"], "label");
        return line;
    }

    /// <summary>A record the form works on (<c>record</c>, or the line <c>id</c> alone): it comes with the address of the form, so nobody sees it or fills it
    /// in.</summary>
    public static JsonObject RecordLine(string name)
        => new() { ["name"] = name, ["label"] = Shipped("page.record"), ["kind"] = "number", ["required"] = true,
        ["hidden"] = true };

    /// <summary>The name of the form field that fills a field of the model: <c>issueDate</c> of <c>issue-date</c>; a lookup is filled by an id
    /// (<c>supplierId</c> of <c>supplier</c>).</summary>
    public string Filled(string slug)
        => string.Concat(slug.Split('-').Select((word, at) => at == 0 ? word : Capital(word)))
            + (Word(_fields.GetValueOrDefault(slug)?["type"]) == "lookup" ? "Id" : "");

    /// <summary>True for the name of a field of the model.</summary>
    public bool Has(string name) => _fields.ContainsKey(name);

    /// <summary>The field of the model a line of a form fills; null when it fills none.</summary>
    public string? FieldOf(JsonNode? line)
        => Word((line as JsonObject)?[Fills]) ?? ((Word(line) ?? Word((line as JsonObject)?["name"])) is { } name && _fields.ContainsKey(name) ? name : null);

    internal static string SlugOf(string name) => string.Concat(name.Select(c => char.IsUpper(c) ? "-" + char.ToLowerInvariant(c) : c.ToString()));

    private string SlugOf(string name, string? record)
    {
        var own = record == _record;
        if (!name.Any(char.IsUpper) || record?.Contains('.', StringComparison.Ordinal) != true) return name;
        var slug = SlugOf(name);
        return own && !_fields.ContainsKey(slug) && slug.EndsWith("-id", StringComparison.Ordinal)
            && Word(_fields.GetValueOrDefault(slug[..^3])?["type"]) == "lookup" ? slug[..^3] : slug;
    }

    public void WriteMap(JsonObject? write)
    {
        if (write?["map"] is JsonArray names && names.All(n => Word(n) != AskedField.All)
            && NameList(names, n => SlugOf(n, Word(write["model"]) ?? _record)) is { } map)
            write["map"] = map;
    }

    /// <summary>Writes out what a source reads: a name in camel case in <c>fields</c> reads its field under that name (<c>as</c>), <c>as</c> itself
    /// may be a list of names, and the stages may be written short (<see cref="StageShapes"/>).</summary>
    public void WriteNames(JsonObject asked, string? provider)
    {
        if (asked["as"] is JsonArray names && NameList(names, n => SlugOf(n, Word(asked["model"]))) is { } seconds) asked["as"] = seconds;
        if (provider == "record" && asked["fields"] is JsonArray fields)
        {
            var read = new JsonArray();
            var places = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var line in fields.Select(f => f?.DeepClone()))
            {
                if ((Word(line) ?? Word((line as JsonObject)?["name"])) is not { } name) { read.Add(line); continue; }
                var slug = SlugOf(name, Word(asked["model"]));
                if (slug != name && (asked["as"] ??= new JsonObject()) is JsonObject second) second[name] ??= slug;
                JsonNode field = line is JsonObject said ? Over([], said.Append(KeyValuePair.Create("name", (JsonNode?)slug))) : slug;
                if (places.TryAdd(slug, read.Count)) read.Add(field);
                else if (field is not JsonObject) read[places[slug]] = field;   // read twice: a plain name wins over one that says it is hidden
            }
            asked["fields"] = read;
        }
        foreach (var stage in (asked["stages"] as JsonArray ?? []).OfType<JsonObject>()) StageShapes.WriteOut(stage);
    }

    // A list in place of an object of names: each name with what it stands for, and an object among them for those that say something else; null when it is no
    // such list
    internal static JsonObject? NameList(JsonArray written, Func<string, string> standsFor)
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
        asked["model"] = _record;
        if (provider == "record") asked["fields"] = new JsonArray(_fields.Keys.Append("is-active").Select(n => (JsonNode?)n).ToArray());
        return asked;
    }

    /// <summary>The names besides the fields that the rows of a source give when they are rows of the model (<see cref="NamesOf"/>); null when they are
    /// not.</summary>
    public IReadOnlyDictionary<string, string>? NamesOfOwn(JsonObject? asked) => asked is not null && _record.Length > 0
        && Word(asked["model"]) == _record ? NamesOf(asked) : null;

    /// <summary>The names a source gives besides the fields, each with its field: the text of a lookup, a second name of a field.</summary>
    public static IReadOnlyDictionary<string, string> NamesOf(JsonObject asked)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var lookup in (asked["lookups"] as JsonArray ?? []).OfType<JsonObject>())
            if (Word(lookup["name"]) is { } name && Word(lookup["field"]) is { } field) names[name] = field;
        foreach (var (name, path) in asked["lookups"] as JsonObject ?? new JsonObject())   // the short form: "discipline.name"
            if (Word(path) is { } way) names[name] = way.Split('.')[0];
        foreach (var (name, field) in asked["as"] as JsonObject ?? new JsonObject())
            if (Word(field) is { } of) names[name] = of;
        return names;
    }

    /// <summary>The model as an action names it; nothing in a container that is no model.</summary>
    public JsonObject Named() => _record.Length == 0 ? [] : new() { ["model"] = _record };

    // how a page shows a name: the title of its field, the type of its value, and whether it is long; the text of a lookup is headed by the lookup field
    private (JsonNode? Title, string? Type, bool Long) Shown(string? name, IReadOnlyDictionary<string, string> names)
    {
        if (name is null) return default;
        var slug = SlugIn(name, names)!;
        if (_fields.GetValueOrDefault(slug) is { } field)
            return (TitleOf(slug, field), ShownType(Word(field["type"])), On(field["multiline"]));
        return SystemColumns.TryGetValue(slug, out var s) ? (Text(s.Fa, s.En), s.Type, false) : default;
    }

    // the text of a name nothing nearer names: the standard one, else the title of the field of the model it is the camel case of
    private JsonNode? TextOf(string? name) => StandardTexts.Of(name)
        ?? (name is not null && SlugOf(name, _record) is var slug && _fields.GetValueOrDefault(slug) is { } field ? TitleOf(slug, field) : null);

    /// <summary>The title of a field: its own, else the standard text of its name.</summary>
    public static JsonNode? TitleOf(string slug, JsonObject field) => field.ContainsKey("title") ? field["title"]?.DeepClone() : StandardTexts.Of(slug);

    /// <summary>A column of a table that stands among other parts of a page. Written as a name, or as an object that names it in <c>field</c>, it takes the
    /// title and the type of the field when the rows are the model's (<paramref name="names"/>, <see cref="NamesOfOwn"/>), else the text of the name.</summary>
    public JsonNode? PartColumn(JsonNode? written, IReadOnlyDictionary<string, string>? names)
    {
        var line = written as JsonObject;
        if (line?["actions"] is JsonArray && !line.ContainsKey("key")) return Over(ButtonsColumn(null, null), line);
        if ((line is null ? Word(written) : line.ContainsKey("key") ? null : Word(line[Fills])) is not { } name) return written?.DeepClone();
        var column = names is null ? new JsonObject { ["key"] = name } : ListColumn(name, names, null);
        if (column["header"] is null && !SystemColumns.ContainsKey(name)) column["header"] = TextOf(name);
        return Over(column, line?.Where(p => p.Key != Fills) ?? []);
    }

    /// <summary>The column of the buttons of a row: nothing to sort or filter. <paramref name="inRow"/> of them stand in the row, the others in its menu.</summary>
    public static JsonObject ButtonsColumn(JsonNode? width, JsonArray? buttons, JsonNode? inRow = null)
    {
        var column = new JsonObject { ["key"] = "_actions", ["type"] = "actions", ["width"] = width?.DeepClone(), ["sortable"] = false, ["filterable"] = false };
        if (inRow is not null) column["inlineActions"] = inRow.DeepClone();
        column["actions"] = buttons;
        return column;
    }

    /// <summary>The columns of a list or part as it is shown: <c>"buttonsShown": false</c> leaves out the column of the buttons, however it is written.</summary>
    public static JsonArray ShownColumns(JsonArray columns, JsonObject place)
        => place["buttonsShown"] is JsonValue shown && shown.TryGetValue(out bool yes) && !yes
            ? new JsonArray(columns.Where(c => (c as JsonObject)?["actions"] is not JsonArray).Select(c => c?.DeepClone()).ToArray()) : columns;

    /// <summary>A line that is only labelled: a field of the arguments of a page.</summary>
    public JsonObject Labelled(string? name, IReadOnlyDictionary<string, string> names)
        => new() { ["key"] = name, ["label"] = Shown(name, names).Title ?? TextOf(name) };

    /// <summary>What heads a column of a list that writes no title of its own.</summary>
    public JsonNode? ColumnTitle(string name, JsonObject? rows) => ListColumn(name, NamesOf(rows ?? []), null)["header"] ?? StandardTexts.Of(name);

    public JsonObject Filter(string? name) => new() { ["name"] = name, ["label"] = TextOf(name) };

    /// <summary>A column of a list; the grid heads a system column and one with a standard text itself.</summary>
    public JsonObject ListColumn(string? name, IReadOnlyDictionary<string, string> names, JsonNode? width)
    {
        var (title, type, _) = Shown(name, names);
        return new() { ["key"] = name, ["header"] = name is not null && SystemColumns.ContainsKey(name) ? null
            : title ?? (StandardTexts.Of(name) is null ? TextOf(name) : null), ["type"] = type, ["width"] = width?.DeepClone(),
            ["labels"] = ChoicesOf(name, names) };
    }

    /// <summary>The titles a page shows for the values of a choice, a value list or a status, by the name of the field or the second name the rows give it
    /// (<paramref name="names"/>); null for any other name, and for the words already in use, which have no title.</summary>
    public string? ChoicesOf(string? name, IReadOnlyDictionary<string, string> names)
        => OwnSlug(SlugIn(name, names)) is { } slug && _fields[slug] is var field && (field["choices"] is JsonArray || Word(field["type"]) == "status"
            || (Word(field["choices"]) ?? Word(field["list"])) is not (null or "used")) ? $"{_record}.{slug}" : null;

    // the field a page names: by itself, else by the second name the rows give it
    private string? SlugIn(string? name, IReadOnlyDictionary<string, string> names)
        => name is null || _fields.ContainsKey(name) ? name : names.GetValueOrDefault(name) ?? name;

    // the field of the model a page names by its slug, or by the camel case of it
    private string? OwnSlug(string? name)
        => name is not null && _record.Length > 0 && (_fields.ContainsKey(name) ? name : SlugOf(name, _record)) is var slug && _fields.ContainsKey(slug)
            ? slug : null;

    /// <summary>A page shows a file field of a record as a link to its file, which the engine's own action <c>m.x.file</c> opens.</summary>
    public static void WriteFile(JsonObject shown, string record, string slug)
    {
        shown["type"] = "file";
        shown["hrefTemplate"] = $"/a/{record}.file?id={{{{id}}}}&field={slug}";
    }

    public JsonObject DetailField(string? name, IReadOnlyDictionary<string, string> names)
    {
        var (title, type, wide) = Shown(name, names);
        var shown = new JsonObject { ["key"] = name, ["label"] = title ?? TextOf(name), ["type"] = type, ["wide"] = wide ? true : null,
            ["labels"] = ChoicesOf(name, names) };
        if (OwnSlug(name) is { } slug && Word(_fields[slug]["type"]) == "file") WriteFile(shown, _record, slug);
        return shown;
    }

    public JsonObject ExportColumn(string? name, IReadOnlyDictionary<string, string> names)
        => new() { ["field"] = name, ["header"] = Shown(name, names).Title };

    /// <summary>The input of a field. At the address of the model (<paramref name="ofModel"/>) the form lists the choices of the model itself.</summary>
    public JsonObject FormField(string? name, bool ofModel = false)
    {
        if (name is null || _fields.GetValueOrDefault(name) is not { } f)
            return new() { ["name"] = name, ["label"] = StandardTexts.Of(name), ["kind"] = "text" };
        var type = Word(f["type"]) ?? "text";
        var listed = f["choices"] is JsonArray { Count: > 0 } or JsonValue;   // a field with choices offers them (m.x.f.options)
        var used = Word(f["choices"]) == "used";
        var line = new FieldInput(name, type, TitleOf(name, f))
        {
            Multiline = On(f["multiline"]), Listed = listed, Open = used || On(f["newValues"]), Required = On(f["required"]),
            Choices = listed ? ofModel && !used ? null : $"{_record}.{name}"
                : type switch { "lookup" => Word(f["target"]), "choice" => Word(f["list"]), _ => null },
            MaxLength = f["maxLength"], Min = f["min"], Max = f["max"],
        }.Line(ofModel);
        if (Word(line["kind"]) == FieldInput.Long) line["span"] = 2;
        if (Word(f["numberingScheme"]?["type"]) is { } scheme) line["numberedBy"] = scheme;
        return line;
    }

    /// <summary>The source of the choices of a model or of one of its fields.</summary>
    public static string? OptionsOf(string? of) => of is null ? null : of + ".options";

    /// <summary>The names of the texts of the fields in the rows of the model (<see cref="LabelColumn"/>), each with its field.</summary>
    public IReadOnlyDictionary<string, string> LabelNames => _fields.Keys.ToDictionary(LabelColumn, StringComparer.Ordinal);

    /// <summary>The column of the text of a lookup, a choice or a status in the rows of a model; an underscore never occurs in a slug, so it never meets a
    /// field.</summary>
    public static string LabelColumn(string slug) => slug + "_label";
}
