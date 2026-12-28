using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Common;

namespace PEMS.Application.Definitions;

/// <summary>
/// One input of the form that edits a part of a definition: the property <paramref name="Name"/> (empty: the value itself), its input type (a
/// <see cref="DefinitionValueTypes"/> of one value or <see cref="DefinitionParts.Lines"/>), what the catalog says of it, and its value now.
/// </summary>
public sealed record PartInput(string Name, string Type, SchemaProperty Property, JsonNode? Value);

/// <summary>
/// a part of a definition as a form, with no JSON typed. Any object of any definition is a part; its inputs are the properties the catalog declares and the
/// published definitions use there (<see cref="SchemaProperty"/>). A value in one line, a text in two languages and a list of plain texts are inputs of the
/// form; an object and a list of objects are parts of their own.
/// Pure: nothing here names a kind, a section or a module.
/// </summary>
public static partial class DefinitionParts
{
    /// <summary>The input type besides the value types: a list of plain texts, one in each line.</summary>
    public const string Lines = "lines";

    /// <summary>What the form writes: an object at the pointer, a new item of the list there, a new named entry of the object there, or the whole list of plain
    /// texts there.</summary>
    public const string Whole = "whole", Item = "item", Entry = "entry", Values = "values";

    /// <summary>The names of the fields of the form: the shape, the name of a new entry, and <c>part-{type}-{property}</c> for an input.</summary>
    public const string Prefix = "part-", ShapeField = Prefix + "shape", NameField = Prefix + "name";

    public static string FieldName(string type, string property) => $"{Prefix}{type}-{property}";

    /// <summary>A list of plain texts only (an empty one too): it is written as lines, not opened as parts.</summary>
    public static bool IsPlain(JsonNode? node) => node is JsonArray list && list.All(i => i is JsonValue v && v.GetValueKind() == JsonValueKind.String);

    /// <summary>The property a plain text stands for in the list at (or around) <paramref name="pointer"/> of a definition, as the catalog says (its
    /// <c>short</c>); null when a text is only a text there.</summary>
    public static string? ShortOf(string kind, JsonNode? document, string pointer)
    {
        var schema = DefinitionCatalog.SchemaFor(kind, document as JsonObject);
        string? At(string at) => (DefinitionSchemas.SchemaAt(DefinitionCatalog.Root, schema, JsonPointer.Segments(at)) as JsonObject)?["short"]?.ToString();
        return At(pointer) ?? (JsonPointer.Segments(pointer) is { Count: > 0 } segments && int.TryParse(segments[^1], out _) ? At(JsonPointer.Parent(pointer))
            : null);
    }

    /// <summary>A plain text on the way to <paramref name="pointer"/> that stands for a part (a column or field written by its name) becomes that part, so it
    /// can hold what is written under it.</summary>
    public static void Grow(string kind, JsonObject root, string pointer)
    {
        var segments = JsonPointer.Segments(pointer);
        for (var i = 1; i < segments.Count; i++)
        {
            var at = JsonPointer.Of(segments.Take(i));
            if (JsonPointer.Resolve(root, at) is JsonValue text && text.GetValueKind() == JsonValueKind.String && ShortOf(kind, root, at) is { } name)
                Put(root, at, new JsonObject { [name] = text.DeepClone() });
        }
    }

    /// <summary>The inputs of <paramref name="part"/> (null: a new one) among <paramref name="properties"/>. A property that is a part of its own (an object, a
    /// list of objects) is not one of them.</summary>
    public static IReadOnlyList<PartInput> Inputs(JsonObject? part, IReadOnlyList<SchemaProperty> properties)
        => properties.Select(p => InputType(p, part?[p.Name], part?.ContainsKey(p.Name) == true) is { } type ? new PartInput(p.Name, type, p, part?[p.Name])
            : null).OfType<PartInput>().ToList();

    private static string? InputType(SchemaProperty property, JsonNode? value, bool present)
    {
        var type = present && value is not null ? DefinitionValueTypes.Of(value) : property.Type;
        if (type == DefinitionValueTypes.List)
            return property.Short is null && (present ? IsPlain(value) : property.ItemType == DefinitionValueTypes.Text) ? Lines : null;
        if (type == DefinitionValueTypes.Empty) return property.Of is null && property.Choices.Count == 0 ? null : DefinitionValueTypes.Text;
        return type == DefinitionValueTypes.Object ? null : type;
    }

    /// <summary>The posted names and values of an input that shows <paramref name="value"/>: one, or the two languages of a text.</summary>
    public static IEnumerable<(string Field, string Text)> Shown(string type, string property, JsonNode? value) => type switch
    {
        DefinitionValueTypes.Texts => [(FieldName("en", property), TextOf((value as JsonObject)?["en"])),
            (FieldName("fa", property), TextOf((value as JsonObject)?["fa"]))],
        Lines => [(FieldName(type, property), string.Join('\n', (value as JsonArray ?? []).Select(TextOf)))],
        _ => [(FieldName(type, property), TextOf(value))],
    };

    private static string TextOf(JsonNode? node) => node is not JsonValue v ? "" : v.GetValueKind() switch
    {
        JsonValueKind.String => v.GetValue<string>(),
        JsonValueKind.Null => "",
        _ => v.ToJsonString(),
    };

    /// <summary>
    /// Writes the posted inputs at <paramref name="pointer"/> of <paramref name="root"/> as the posted shape says; null when written, else the refusal in both
    /// languages. An input that was not changed leaves its value as it is, an empty one takes the property away. A part of a list with nothing but its
    /// <paramref name="shortName"/> is written as that plain text.
    /// </summary>
    public static OperationAnswer? Write(JsonObject root, string pointer, IReadOnlyDictionary<string, string?> posted, string? shortName)
    {
        var shape = posted.GetValueOrDefault(ShapeField);
        if (shape is not (Whole or Item or Entry or Values)) return Refuse("The form is out of date. Open it again.", "فرم قدیمی است. دوباره آن را باز کنید.");
        var current = shape is Whole or Values ? JsonPointer.Resolve(root, pointer) : null;
        var part = current as JsonObject ?? new JsonObject();
        if (current is JsonValue && shortName is not null) part[shortName] = current.DeepClone();
        if (shape == Values) part[""] = current?.DeepClone();
        if (WriteInputs(part, posted) is { } refused) return refused;

        JsonNode? written = part;
        if (part.ContainsKey("") || shape == Values) written = part[""]?.DeepClone();   // the value itself, not an object
        else if (shape != Entry && shortName is not null && part.Count == 1 && part[shortName] is JsonValue only) written = only.DeepClone();
        if (ReferenceEquals(written, current)) return null;
        return shape switch
        {
            Item => Append(root, pointer, written),
            Entry => AddEntry(root, pointer, posted.GetValueOrDefault(NameField)?.Trim() ?? "", written),
            _ => Put(root, pointer, written),
        };
    }

    [GeneratedRegex("^part-(text|number|yes-no|en|fa|lines)-(.*)$", RegexOptions.Singleline)]
    private static partial Regex InputField();

    private static OperationAnswer? WriteInputs(JsonObject part, IReadOnlyDictionary<string, string?> posted)
    {
        foreach (var (field, text) in posted)
        {
            if (InputField().Match(field) is not { Success: true } input) continue;
            var (type, property) = (input.Groups[1].Value, input.Groups[2].Value);
            if (type == "fa") continue;   // written with its English
            var refused = type == "en" ? WriteTexts(part, property, text, posted.GetValueOrDefault(FieldName("fa", property)))
                : WriteValue(part, property, type, Normal(text));
            if (refused is not null) return refused;
        }
        return null;
    }

    private static OperationAnswer Refuse(string en, string fa) => new(false, en, fa);

    private static string Normal(string? text) => (text ?? "").Replace("\r\n", "\n");

    private static OperationAnswer? WriteValue(JsonObject part, string property, string type, string given)
    {
        if (given.Trim() == Normal(Shown(type, property, part[property]).First().Text).Trim()) return null;
        if (string.IsNullOrWhiteSpace(given)) { part.Remove(property); return null; }
        if (type == DefinitionValueTypes.Number)
        {
            if (!decimal.TryParse(given.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                return Refuse($"{property}: '{given}' is not a number (use digits and a dot).", $"{property}: «{given}» عدد نیست (رقم و نقطه به کار ببرید).");
            part[property] = number == decimal.Truncate(number) && number >= long.MinValue && number <= long.MaxValue ? JsonValue.Create((long)number)
                : JsonValue.Create(number);
            return null;
        }
        part[property] = type switch
        {
            DefinitionValueTypes.YesNo => JsonValue.Create(given.Trim() == "true"),
            Lines => new JsonArray(given.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()),
            _ => JsonValue.Create(given.Trim()),
        };
        return null;
    }

    private static OperationAnswer? WriteTexts(JsonObject part, string property, string? en, string? fa)
    {
        var (english, persian) = (Normal(en).Trim(), Normal(fa).Trim());
        if (Shown(DefinitionValueTypes.Texts, property, part[property]).Select(s => Normal(s.Text).Trim()).SequenceEqual([english, persian])) return null;
        if (english.Length == 0 && persian.Length == 0) { part.Remove(property); return null; }
        if (english.Length == 0 || persian.Length == 0)
            return Refuse($"{property}: a text needs both English and Persian.", $"{property}: متن باید هم انگلیسی و هم فارسی داشته باشد.");
        if (part[property] is not JsonObject texts) part[property] = texts = new JsonObject();
        if (TextOf(texts["en"]) != english) texts["en"] = english;
        if (TextOf(texts["fa"]) != persian) texts["fa"] = persian;
        return null;
    }

    private static OperationAnswer? Append(JsonObject root, string pointer, JsonNode? item)
    {
        if (item is null) return Refuse("Give the new part a value.", "برای بخش تازه مقداری بنویسید.");
        if (JsonPointer.Resolve(root, pointer) is JsonArray list) { list.Add(item); return null; }
        return Put(root, pointer, new JsonArray(item));
    }

    private static OperationAnswer? AddEntry(JsonObject root, string pointer, string name, JsonNode? entry)
    {
        if (entry is null) return Refuse("Give the new part a value.", "برای بخش تازه مقداری بنویسید.");
        if (name.Length == 0) return Refuse("Give the new part a name.", "برای بخش تازه نامی بنویسید.");
        if (JsonPointer.Resolve(root, pointer) is JsonObject held && held.ContainsKey(name))
            return Refuse($"There is already a part named '{name}' here.", $"بخشی با نام «{name}» اینجا هست.");
        return Put(root, JsonPointer.Append(pointer, name), entry);
    }

    // sets the value at the pointer (null takes it away); the objects on the way are made when they are missing
    private static OperationAnswer? Put(JsonObject root, string pointer, JsonNode? value)
    {
        var segments = JsonPointer.Segments(pointer);
        if (segments.Count == 0) return Refuse("The whole definition is not written here.", "کل تعریف از اینجا نوشته نمی‌شود.");
        JsonNode node = root;
        for (var i = 0; i < segments.Count - 1; i++)
        {
            var next = JsonPointer.Resolve(node, JsonPointer.Of([segments[i]]));
            if (next is null && node is JsonObject here) here[segments[i]] = next = new JsonObject();
            if (next is null)
                return Refuse($"There is nothing at {JsonPointer.Of(segments.Take(i + 1))}.", $"در {JsonPointer.Of(segments.Take(i + 1))} چیزی نیست.");
            node = next;
        }
        switch (node)
        {
            case JsonObject o when value is null: o.Remove(segments[^1]); return null;
            case JsonObject o: o[segments[^1]] = value; return null;
            case JsonArray a when int.TryParse(segments[^1], out var at) && at >= 0 && at < a.Count: a[at] = value; return null;
            default: return Refuse($"There is no place for a value at {pointer}.", $"در {pointer} جایی برای مقدار نیست.");
        }
    }
}
