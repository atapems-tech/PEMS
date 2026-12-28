using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

// the generic definition editor needs, at any JSON Pointer of any kind's payload, the properties the kind expects there. A kind may declare a JSON Schema
// (IDefinitionKindSchema); otherwise the schema is inferred from the kind's published definitions (the database is the example). Nothing here knows a kind, a
// module or a screen.

/// <summary>A kind that declares the JSON Schema of its payload. Optional: a kind without it gets a schema inferred from its published definitions.</summary>
public interface IDefinitionKindSchema
{
    string Key { get; }
    JsonNode Schema { get; }
}

/// <summary>
/// One property expected at a pointer: name, value type (<see cref="DefinitionValueTypes"/>), required, in how many of the <paramref name="Seen"/> parents it
/// is present, a few values seen, a description, and where it comes from (<c>schema</c>: declared, <c>inferred</c>: from the published definitions).
/// </summary>
public sealed record SchemaProperty(string Name, string Type, bool Required, int Present, int Seen, IReadOnlyList<string> Examples, string? Description,
    string Source)
{
    /// <summary>What the value is a name of (the <c>of</c> of a catalog line: fields, models, permissions, statuses): the editor offers those names.</summary>
    public string? Of { get; init; }

    /// <summary>The values a declared line allows (its <c>enum</c>).</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>The value type of the items of a list; empty when it is not known.</summary>
    public string ItemType { get; init; } = DefinitionValueTypes.Empty;

    /// <summary>The property a plain text in the list stands for (the <c>short</c> of a catalog line): <c>"tag"</c> is <c>{ "key": "tag" }</c>.</summary>
    public string? Short { get; init; }
}

/// <summary>
/// what the catalog adds to the inference of a part. <paramref name="Schema"/>: the declared schema of the document (its keyed places match every entry),
/// resolved in
/// <paramref name="Root"/>; <paramref name="Like"/>: the edited document, and <paramref name="Discriminators"/>: the property names by which an example must
/// agree with it along the pointer.
/// </summary>
public sealed record InferOptions(JsonNode? Schema = null, JsonNode? Root = null, JsonNode? Like = null, IReadOnlyList<string>? Discriminators = null);

/// <summary>The value types the editor shows and edits: one word per JSON shape, with a fa/en language map (<c>texts</c>) told apart from an ordinary
/// object.</summary>
public static class DefinitionValueTypes
{
    public const string Object = "object", List = "list", Text = "text", Texts = "texts", Number = "number", YesNo = "yes-no", Empty = "empty";

    public static string Of(JsonNode? node) => node switch
    {
        null => Empty,
        JsonArray => List,
        JsonObject o when IsTexts(o) => Texts,
        JsonObject => Object,
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => Text,
            JsonValueKind.Number => Number,
            JsonValueKind.True or JsonValueKind.False => YesNo,
            _ => Empty
        },
        _ => Empty
    };

    /// <summary>A language map: at least one of <c>fa</c>, <c>en</c>, and every value a text (the rule of the translation report).</summary>
    public static bool IsTexts(JsonObject o)
        => o.Count > 0 && o.Any(p => p.Key is "fa" or "en") && o.All(p => p.Value is JsonValue v && v.GetValueKind() == JsonValueKind.String);

    /// <summary>The editor type of a JSON Schema node (a type word or a list of them, a oneOf/anyOf of a text and a language map is <c>texts</c>).</summary>
    public static string OfSchema(JsonNode? schema)
    {
        if (schema is not JsonObject s) return Empty;
        foreach (var alt in new[] { "oneOf", "anyOf" })
            if (s[alt] is JsonArray options)
            {
                var types = options.Select(OfSchema).Where(t => t != Empty).Distinct().ToList();
                if (types.Contains(Texts) || (types.Contains(Text)
                    && options.OfType<JsonObject>().Any(o => o["additionalProperties"] is JsonObject ap && ap["type"]?.ToString() == "string"))) return Texts;
                if (types.Count > 0) return types[0];
            }
        var type = s["type"] switch
        {
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            JsonArray a => a.Select(t => t?.ToString()).FirstOrDefault(t => t is not null && t != "null"),
            _ => s.ContainsKey("properties") ? "object" : s.ContainsKey("items") ? "array" : null
        };
        return type switch
        {
            "object" => s["additionalProperties"] is JsonObject ap && ap["type"]?.ToString() == "string" && !s.ContainsKey("properties") ? Texts : Object,
            "array" => List,
            "string" => Text,
            "number" or "integer" => Number,
            "boolean" => YesNo,
            _ => Empty
        };
    }
}

/// <summary>JSON Pointer (RFC 6901) helpers: segments, escaping, parent, append and resolution over a <see cref="JsonNode"/>.</summary>
public static class JsonPointer
{
    public static string Escape(string segment) => segment.Replace("~", "~0").Replace("/", "~1");
    public static string Unescape(string segment) => segment.Replace("~1", "/").Replace("~0", "~");

    /// <summary>The unescaped segments; "", "/" and null are the root (no segment).</summary>
    public static IReadOnlyList<string> Segments(string? pointer)
        => string.IsNullOrEmpty(pointer) || pointer == "/" ? Array.Empty<string>() : pointer.TrimStart('/').Split('/').Select(Unescape).ToList();

    public static string Of(IEnumerable<string> segments)
    {
        var text = string.Concat(segments.Select(s => "/" + Escape(s)));
        return text.Length == 0 ? "/" : text;
    }

    public static string Append(string? pointer, string segment) => Of(Segments(pointer).Append(segment));

    /// <summary>The pointer one level up; the root's parent is the root.</summary>
    public static string Parent(string? pointer)
    {
        var s = Segments(pointer);
        return s.Count == 0 ? "/" : Of(s.Take(s.Count - 1));
    }

    /// <summary>The node at the pointer, or null when a segment does not exist (a JSON null value also answers null).</summary>
    public static JsonNode? Resolve(JsonNode? root, string? pointer)
    {
        var node = root;
        foreach (var segment in Segments(pointer))
            node = node switch
            {
                JsonObject o => o[segment],
                JsonArray a when int.TryParse(segment, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null
            };
        return node;
    }
}

/// <summary>
/// The properties a kind expects at a pointer: from a declared JSON Schema (<see cref="FromSchema"/>), inferred from example payloads (<see cref="Infer"/>), or
/// both merged (<see cref="Merge"/>, declared first). A numeric segment of the pointer stands for any item of a list, so <c>/fields/3</c> is read as "an item
/// of fields" across every example.
/// </summary>
public static class DefinitionSchemas
{
    private const int MaxExamples = 3;

    /// <summary>
    /// Infers the properties at <paramref name="pointer"/> from <paramref name="payloads"/>: every node of every payload that matches the pointer (a numeric
    /// segment matches every item of a list) is a parent; a list parent stands for its items. Required = present in every parent (and at least two parents
    /// seen); the type is the most frequent one.
    /// </summary>
    public static IReadOnlyList<SchemaProperty> Infer(IEnumerable<JsonNode?> payloads, string? pointer) => Infer(payloads, pointer, null);

    /// <summary>
    /// <see cref="Infer(IEnumerable{JsonNode?}, string?)"/> with what the catalog knows (<see cref="InferOptions"/>): a segment under a keyed place of the
    /// declared schema (an object with <c>additionalProperties</c>: the imports of a model by key, the members of a section) matches every entry of that place,
    /// and the examples are narrowed to the parts that agree with the edited one on its discriminators (the parameters of an action are learned from the
    /// actions of the same handler). When the narrowing leaves the edited part alone, every example counts.
    /// </summary>
    public static IReadOnlyList<SchemaProperty> Infer(IEnumerable<JsonNode?> payloads, string? pointer, InferOptions? options)
    {
        var segments = JsonPointer.Segments(pointer);
        var all = payloads as IReadOnlyList<JsonNode?> ?? payloads.ToList();
        var keyed = Keyed(options, segments);
        var parents = new List<JsonObject>();
        var narrow = options is { Like: not null, Discriminators.Count: > 0 };
        foreach (var payload in all)
            Collect(payload, segments, 0, parents, keyed, narrow ? options!.Like : null, narrow ? options!.Discriminators : null, narrow);
        if (narrow && parents.Count <= 1)
        {
            parents.Clear();
            foreach (var payload in all) Collect(payload, segments, 0, parents, keyed, null, null, false);
        }

        var items = new Dictionary<string, string>(StringComparer.Ordinal);   // what the lists of a property hold: plain texts in every one, or parts
        var stats = new Dictionary<string, (int Present, Dictionary<string, int> Types, List<string> Examples, int Order)>(StringComparer.Ordinal);
        foreach (var parent in parents)
            foreach (var (name, value) in parent)
            {
                if (!stats.TryGetValue(name, out var s)) s = (0, new Dictionary<string, int>(StringComparer.Ordinal), [], stats.Count);
                var type = DefinitionValueTypes.Of(value);
                s.Types[type] = s.Types.GetValueOrDefault(type) + 1;
                if (value is JsonArray { Count: > 0 } list)
                    items[name] = DefinitionParts.IsPlain(list) && items.GetValueOrDefault(name) != DefinitionValueTypes.Object ? DefinitionValueTypes.Text
                        : DefinitionValueTypes.Object;
                if (value is JsonValue && s.Examples.Count < MaxExamples)
                {
                    var text = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
                    if (text.Length <= 80 && !s.Examples.Contains(text)) s.Examples.Add(text);
                }
                stats[name] = (s.Present + 1, s.Types, s.Examples, s.Order);
            }

        return stats
            .Select(p => new SchemaProperty(p.Key, p.Value.Types.OrderByDescending(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal).First().Key,
                parents.Count >= 2 && p.Value.Present == parents.Count, p.Value.Present, parents.Count, p.Value.Examples, null,
                    "inferred") { ItemType = items.GetValueOrDefault(p.Key, DefinitionValueTypes.Empty) })
            .OrderByDescending(p => p.Required).ThenByDescending(p => p.Present).ThenBy(p => stats[p.Name].Order)
            .ToList();
    }

    // which segments of the pointer are entries of a keyed place of the declared schema (they match every entry of that place in an example)
    private static bool[] Keyed(InferOptions? options, IReadOnlyList<string> segments)
    {
        var keyed = new bool[segments.Count];
        if (options?.Schema is null) return keyed;
        for (var i = 0; i < segments.Count; i++)
            keyed[i] = !int.TryParse(segments[i], out _)
                && SchemaAt(options.Root ?? options.Schema, options.Schema, segments.Take(i).ToList()) is JsonObject place
                && place["additionalProperties"] is JsonObject && !(place["properties"] is JsonObject named && named.ContainsKey(segments[i]));
        return keyed;
    }

    // false when the edited part names a discriminator and the example does not carry the same value
    private static bool Agrees(JsonObject example, JsonNode? like, IReadOnlyList<string>? discriminators)
    {
        if (like is not JsonObject mine || discriminators is null) return true;
        foreach (var name in discriminators)
            if (mine[name] is JsonValue m && m.GetValueKind() == JsonValueKind.String
                && !(example[name] is JsonValue e && e.GetValueKind() == JsonValueKind.String && e.GetValue<string>() == m.GetValue<string>())) return false;
        return true;
    }

    private static void Collect(JsonNode? node, IReadOnlyList<string> segments, int at, List<JsonObject> into, bool[] keyed, JsonNode? like,
        IReadOnlyList<string>? discriminators, bool narrow)
    {
        if (node is null) return;
        if (narrow && node is JsonObject here && !Agrees(here, like, discriminators)) return;
        if (at == segments.Count)
        {
            if (node is JsonObject o && !DefinitionValueTypes.IsTexts(o)) into.Add(o);
            else if (node is JsonArray items) foreach (var item in items) if (item is JsonObject io && !DefinitionValueTypes.IsTexts(io)) into.Add(io);
            return;
        }
        var segment = segments[at];
        var next = narrow ? JsonPointer.Resolve(like, JsonPointer.Of([segment])) : null;
        switch (node)
        {
            case JsonObject obj when keyed[at]:
                foreach (var (_, entry) in obj) Collect(entry, segments, at + 1, into, keyed, next, discriminators, narrow);
                break;
            case JsonObject obj when obj.TryGetPropertyValue(segment, out var child):
                Collect(child, segments, at + 1, into, keyed, next, discriminators, narrow);
                break;
            case JsonArray array when int.TryParse(segment, out _):
                foreach (var item in array) Collect(item, segments, at + 1, into, keyed, next, discriminators, narrow);
                break;
        }
    }

    /// <summary>
    /// The properties a JSON Schema declares at <paramref name="pointer"/>: follows <c>properties</c> by name and <c>items</c> for a numeric segment, resolves
    /// local <c>$ref</c>s (<c>#/...</c>) and the first object branch of a <c>oneOf</c>/<c>anyOf</c>. A list at the pointer answers the properties of its items.
    /// Empty when the schema does not reach the pointer.
    /// </summary>
    public static IReadOnlyList<SchemaProperty> FromSchema(JsonNode? schema, string? pointer) => FromSchema(schema, schema, pointer, null);

    /// <summary>
    /// <see cref="FromSchema(JsonNode?, string?)"/> for a schema inside a larger document (<paramref name="root"/>: where a <c>$ref</c> is resolved, the
    /// catalog), with the description in the language asked (a description is a text or a <c>{ fa, en }</c> map; one written beside a <c>$ref</c> wins over the
    /// referred one).
    /// </summary>
    public static IReadOnlyList<SchemaProperty> FromSchema(JsonNode? root, JsonNode? schema, string? pointer, string? culture)
    {
        var node = SchemaAt(root, schema, JsonPointer.Segments(pointer));
        if (node is JsonObject s && DefinitionValueTypes.OfSchema(s) == DefinitionValueTypes.List) node = Deref(root, s["items"]);
        if (node is not JsonObject obj || Deref(root, obj)?["properties"] is not JsonObject properties) return [];
        var required = (Deref(root, obj)?["required"] as JsonArray)?.Select(r => r?.ToString()).ToHashSet(StringComparer.Ordinal)
            ?? new HashSet<string?>(StringComparer.Ordinal);
        return properties.Select(p =>
        {
            var ps = Deref(root, p.Value) as JsonObject;
            var examples = (ps?["enum"] as JsonArray)?.Where(e => e is not null).Take(MaxExamples)
                .Select(e => e!.GetValueKind() == JsonValueKind.String ? e.GetValue<string>() : e.ToJsonString()).ToList() ?? new List<string>();
            var description = DefinitionCatalog.Text((p.Value as JsonObject)?["description"], culture) ?? DefinitionCatalog.Text(ps?["description"], culture);
            string? Hint(string name) => ((p.Value as JsonObject)?[name] ?? ps?[name])?.ToString();
            return new SchemaProperty(p.Key, DefinitionValueTypes.OfSchema(ps), required.Contains(p.Key), 0, 0, examples, description, "schema")
            {
                Of = Hint("of"), Short = Hint("short"), Choices = (ps?["enum"] as JsonArray)?.OfType<JsonValue>().Select(e => e.ToString()).ToList() ?? [],
                ItemType = ps?["items"] is { } items ? DefinitionValueTypes.OfSchema(Deref(root, items)) : DefinitionValueTypes.Empty,
            };
        }).ToList();
    }

    /// <summary>The schema node of a value at the given path (null when the schema does not describe it).</summary>
    public static JsonNode? SchemaAt(JsonNode? root, JsonNode? schema, IReadOnlyList<string> segments)
    {
        var node = Deref(root, schema);
        foreach (var segment in segments)
        {
            if (node is not JsonObject s) return null;
            node = Branch(root, s);
            if (node is not JsonObject b) return null;
            if (b["properties"] is JsonObject props && props.TryGetPropertyValue(segment, out var child)) node = Deref(root, child);
            else if (int.TryParse(segment, out _) && b["items"] is { } items) node = Deref(root, items);
            else if (b["additionalProperties"] is JsonObject extra && !int.TryParse(segment, out _)) node = Deref(root, extra);
            else return null;
        }
        return node is JsonObject last ? Branch(root, last) : node;
    }

    /// <summary>The object (or list) branch of a oneOf/anyOf; the schema itself otherwise.</summary>
    private static JsonNode? Branch(JsonNode? root, JsonObject s)
    {
        foreach (var alt in new[] { "oneOf", "anyOf" })
            if (s[alt] is JsonArray options)
                return options.Select(o => Deref(root, o)).OfType<JsonObject>().FirstOrDefault(o => o.ContainsKey("properties") || o.ContainsKey("items")) ?? s;
        return s;
    }

    /// <summary>Follows a local <c>$ref</c> (<c>#</c> or <c>#/a/b</c>) within the root schema, at most eight times.</summary>
    private static JsonNode? Deref(JsonNode? root, JsonNode? node)
    {
        for (var hop = 0; hop < 8 && node is JsonObject o && o["$ref"] is JsonValue r && r.GetValueKind() == JsonValueKind.String; hop++)
        {
            var reference = r.GetValue<string>();
            if (!reference.StartsWith('#')) return node;
            node = JsonPointer.Resolve(root, reference[1..]);
        }
        return node;
    }

    /// <summary>The declared properties first (a missing type or example filled from the inferred one), then the inferred properties the schema does not
    /// name.</summary>
    public static IReadOnlyList<SchemaProperty> Merge(IReadOnlyList<SchemaProperty> declared, IReadOnlyList<SchemaProperty> inferred)
    {
        var seen = inferred.ToDictionary(p => p.Name, StringComparer.Ordinal);
        var merged = declared.Select(d => seen.TryGetValue(d.Name, out var i)
            ? d with { Type = d.Type == DefinitionValueTypes.Empty ? i.Type : d.Type, Present = i.Present, Seen = i.Seen, Examples = d.Examples.Count > 0
                ? d.Examples : i.Examples,
                ItemType = d.ItemType == DefinitionValueTypes.Empty ? i.ItemType : d.ItemType }
            : d).ToList();
        var names = declared.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        merged.AddRange(inferred.Where(i => !names.Contains(i.Name)));
        return merged;
    }
}
