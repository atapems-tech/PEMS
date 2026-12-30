using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Common;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Definitions;

/// <summary>One input of the form that edits a part of a definition.</summary>
public sealed record PartInput(string Name, string Type, SchemaProperty Property, JsonNode? Value);

/// <summary>A part of a definition as a form, with no JSON typed. Pure: nothing here names a kind, a section or a module.</summary>
public static partial class DefinitionParts
{
    /// <summary>The input type besides the value types: a list of plain texts, one in each line.</summary>
    public const string Lines = "lines";

    /// <summary>A list of plain texts that name something (<see cref="SchemaProperty.Of"/>): chosen from those names, posted with commas between them.</summary>
    public const string Names = "names";

    /// <summary>What the form writes: an object at the pointer, a new item of the list there, a new named entry of the object there (one that
    /// is a list begins empty), or the whole list of plain texts there.</summary>
    public const string Whole = "whole", Item = "item", Entry = "entry", ListEntry = "list-entry", Values = "values";

    /// <summary>The names of the fields of the form: the shape, the name of a new entry, and <c>part-{type}-{property}</c> for an input.</summary>
    public const string Prefix = "part-", ShapeField = Prefix + "shape", NameField = Prefix + "name";

    public static string FieldName(string type, string property) => $"{Prefix}{type}-{property}";

    /// <summary>The property a field of the form writes; null for a field that is no input.</summary>
    public static string? PropertyOf(string field) => InputField().Match(field) is { Success: true } input ? input.Groups[2].Value : null;

    /// <summary>A list of plain texts only (an empty one too): it is written as lines, not opened as parts.</summary>
    public static bool IsPlain(JsonNode? node) => node is JsonArray list && list.All(i => Str(i) is not null);

    /// <summary>The property a plain text stands for in the list at (or around) <paramref name="pointer"/> of a definition, as the catalog says (its
    /// <c>short</c>); null when a text is only a text there. <paramref name="stored"/>: the document has all the sections of the definition.</summary>
    public static string? ShortOf(string kind, JsonNode? document, string pointer, bool stored)
    {
        var schema = DefinitionCatalog.SchemaFor(kind, document as JsonObject, stored);
        string? At(string at) => (DefinitionSchemas.SchemaAt(DefinitionCatalog.Root, schema, JsonPointer.Segments(at)) as JsonObject)?["short"]?.ToString();
        return At(pointer) ?? (JsonPointer.Segments(pointer) is { Count: > 0 } segments && int.TryParse(segments[^1], out _) ? At(JsonPointer.Parent(pointer))
            : null);
    }

    /// <summary>A plain text on the way to <paramref name="pointer"/> that stands for a part (a column or field written by its name) becomes that part, so it
    /// can hold what is written under it.</summary>
    public static void Grow(string kind, JsonObject root, string pointer, bool stored)
    {
        var segments = JsonPointer.Segments(pointer);
        for (var i = 1; i < segments.Count; i++)
        {
            var at = JsonPointer.Of(segments.Take(i));
            if (Str(JsonPointer.Resolve(root, at)) is { } text && ShortOf(kind, root, at, stored) is { } name)
                Put(root, at, new JsonObject { [name] = text });
        }
    }

    public static IReadOnlyList<PartInput> Inputs(JsonObject? part, IReadOnlyList<SchemaProperty> properties)
        => properties.Select(p => InputType(p, part?[p.Name], part?.ContainsKey(p.Name) == true) is { } type ? new PartInput(p.Name, type, p, part?[p.Name])
            : null).OfType<PartInput>().ToList();

    private static string? InputType(SchemaProperty property, JsonNode? value, bool present)
    {
        var type = present && value is not null ? DefinitionValueTypes.Of(value) : property.Type;
        if (type == DefinitionValueTypes.List)
            return property.Short is null && (value is JsonArray { Count: > 0 } ? IsPlain(value) : property.ItemType == DefinitionValueTypes.Text
                || present && property.ItemType == DefinitionValueTypes.Empty)   // an empty list is what it is declared to be
                    ? property.Of is null || (value as JsonArray)?.Any(i => Str(i)?.Contains(',') == true) == true ? Lines : Names : null;
        if (type == DefinitionValueTypes.Empty) return property.Of is null && property.Choices.Count == 0 ? null : DefinitionValueTypes.Text;
        return type == DefinitionValueTypes.Object ? null : type;
    }

    /// <summary>The posted names and values of an input that shows <paramref name="value"/>: one, or the two languages of a text.</summary>
    public static IEnumerable<(string Field, string Text)> Shown(string type, string property, JsonNode? value) => type switch
    {
        DefinitionValueTypes.Texts => [(FieldName("en", property), TextOf((value as JsonObject)?["en"])),
            (FieldName("fa", property), TextOf((value as JsonObject)?["fa"]))],
        Lines or Names => [(FieldName(type, property), string.Join(Between(type), (value as JsonArray ?? []).Select(TextOf)))],
        _ => [(FieldName(type, property), TextOf(value))],
    };

    private static char Between(string type) => type == Names ? ',' : '\n';

    private static string TextOf(JsonNode? node) => node is not JsonValue v ? "" : v.GetValueKind() switch
    {
        JsonValueKind.String => v.GetValue<string>(),
        JsonValueKind.Null => "",
        _ => v.ToJsonString(),
    };

    /// <summary>Writes the posted inputs at <paramref name="pointer"/> of <paramref name="root"/> as the posted shape says; null when written, else the refusal
    /// in both languages.</summary>
    public static OperationAnswer? Write(JsonObject root, string pointer, IReadOnlyDictionary<string, string?> posted, string? shortName)
    {
        var shape = posted.GetValueOrDefault(ShapeField);
        if (shape is not (Whole or Item or Entry or ListEntry or Values)) return Refuse("part.formOutOfDate");
        var current = shape is Whole or Values ? JsonPointer.Resolve(root, pointer) : null;
        var part = current as JsonObject ?? new JsonObject();
        if (current is JsonValue && shortName is not null) part[shortName] = current.DeepClone();
        if (shape == Values) part[""] = current?.DeepClone();
        if (WriteInputs(part, posted) is { } refused) return refused;

        JsonNode? written = part;
        if (part.ContainsKey("") || shape == Values) written = part[""]?.DeepClone();   // the value itself, not an object
        else if (shape == ListEntry) written = new JsonArray();
        else if (shape != Entry && shortName is not null && part.Count == 1 && part[shortName] is JsonValue only) written = only.DeepClone();
        if (ReferenceEquals(written, current)) return null;
        return shape switch
        {
            Item => Append(root, pointer, written),
            Entry or ListEntry => AddEntry(root, pointer, posted.GetValueOrDefault(NameField)?.Trim() ?? "", written),
            _ => Put(root, pointer, written),
        };
    }

    [GeneratedRegex("^part-(text|number|yes-no|en|fa|lines|names)-(.*)$", RegexOptions.Singleline)]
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

    private static OperationAnswer Refuse(string key, params object?[] values) => InBoth(key, values) is var (en, fa) ? new(false, en, fa) : new(false);

    // the value itself has no name of its own
    private static TranslatableText TitleOf(string property) => property.Length == 0 ? DefaultTexts.Text("definition.value") : InputName(property);

    private static string Normal(string? text) => (text ?? "").Replace("\r\n", "\n");

    private static OperationAnswer? WriteValue(JsonObject part, string property, string type, string given)
    {
        if (given.Trim() == Normal(Shown(type, property, part[property]).First().Text).Trim()) return null;
        if (string.IsNullOrWhiteSpace(given)) { part.Remove(property); return null; }
        if (type == DefinitionValueTypes.Number)
        {
            if (!decimal.TryParse(given.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                return Refuse("part.notNumber", property, given);
            part[property] = number == decimal.Truncate(number) && number >= long.MinValue && number <= long.MaxValue ? JsonValue.Create((long)number)
                : JsonValue.Create(number);
            return null;
        }
        part[property] = type switch
        {
            DefinitionValueTypes.YesNo => JsonValue.Create(given.Trim() == "true"),
            Lines or Names => new JsonArray(given.Split(Between(type), StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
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
            return Refuse("part.textNeedsBoth", TitleOf(property));
        if (part[property] is not JsonObject texts) part[property] = texts = new JsonObject();
        if (TextOf(texts["en"]) != english) texts["en"] = english;
        if (TextOf(texts["fa"]) != persian) texts["fa"] = persian;
        return null;
    }

    private static OperationAnswer? Append(JsonObject root, string pointer, JsonNode? item)
    {
        if (item is null) return Refuse("part.valueMissing");
        if (JsonPointer.Resolve(root, pointer) is JsonArray list) { list.Add(item); return null; }
        return Put(root, pointer, new JsonArray(item));
    }

    /// <summary>The address of a new entry by the name typed for it, or by its English title when the name has no Latin letter; null when neither gives
    /// one.</summary>
    public static string? AddressOf(string name, string? title)
        => Address().IsMatch(name) ? name : new[] { Slug.FromName(name), Slug.FromName(title) }.FirstOrDefault(s => s.Length > 0);

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,80}$")]
    private static partial Regex Address();

    private static OperationAnswer? AddEntry(JsonObject root, string pointer, string name, JsonNode? entry)
    {
        if (entry is null) return Refuse("part.valueMissing");
        if (name.Length == 0) return Refuse("part.nameMissing");
        if (JsonPointer.Resolve(root, pointer) is JsonObject held && held.ContainsKey(name))
            return Refuse("part.nameTaken", name);
        return Put(root, JsonPointer.Append(pointer, name), entry);
    }

    // sets the value at the pointer (null takes it away); the objects on the way are made when they are missing
    private static OperationAnswer? Put(JsonObject root, string pointer, JsonNode? value)
    {
        var segments = JsonPointer.Segments(pointer);
        if (segments.Count == 0) return Refuse("part.wholeNotWritten");
        JsonNode node = root;
        for (var i = 0; i < segments.Count - 1; i++)
        {
            var next = JsonPointer.Resolve(node, JsonPointer.Of([segments[i]]));
            if (next is null && node is JsonObject here) here[segments[i]] = next = new JsonObject();
            if (next is null) return Refuse("part.nothingAt", JsonPointer.Of(segments.Take(i + 1)));
            node = next;
        }
        switch (node)
        {
            case JsonObject o when value is null: o.Remove(segments[^1]); return null;
            case JsonObject o: o[segments[^1]] = value; return null;
            case JsonArray a when int.TryParse(segments[^1], out var at) && at >= 0 && at < a.Count: a[at] = value; return null;
            default: return Refuse("part.noPlaceAt", pointer);
        }
    }
}
