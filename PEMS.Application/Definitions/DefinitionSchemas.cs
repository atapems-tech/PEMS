using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

// SCRUM-1199: the generic definition editor needs, at any JSON Pointer of any kind's payload, the properties the kind expects there. A kind may declare a JSON Schema
// (IDefinitionKindSchema); otherwise the schema is inferred from the kind's published definitions (the database is the example). Nothing here knows a kind, a module or a screen.

/// <summary>A kind that declares the JSON Schema of its payload (SCRUM-1199). Optional: a kind without it gets a schema inferred from its published definitions.</summary>
public interface IDefinitionKindSchema
{
    string Key { get; }
    JsonNode Schema { get; }
}

/// <summary>
/// One property expected at a pointer: name, value type (<see cref="DefinitionValueTypes"/>), required, in how many of the <paramref name="Seen"/> parents it is present, a few values seen, a description,
/// and where it comes from (<c>schema</c>: declared, <c>inferred</c>: from the published definitions).
/// </summary>
public sealed record SchemaProperty(string Name, string Type, bool Required, int Present, int Seen, IReadOnlyList<string> Examples, string? Description, string Source);

/// <summary>The value types the editor shows and edits: one word per JSON shape, with a fa/en language map (<c>texts</c>) told apart from an ordinary object.</summary>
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

    /// <summary>A language map: at least one of <c>fa</c>, <c>en</c>, and every value a text (the rule of the translation report, SCRUM-419).</summary>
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
                if (types.Contains(Texts) || (types.Contains(Text) && options.OfType<JsonObject>().Any(o => o["additionalProperties"] is JsonObject ap && ap["type"]?.ToString() == "string"))) return Texts;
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
/// The properties a kind expects at a pointer (SCRUM-1199): from a declared JSON Schema (<see cref="FromSchema"/>), inferred from example payloads (<see cref="Infer"/>), or both merged
/// (<see cref="Merge"/>, declared first). A numeric segment of the pointer stands for any item of a list, so <c>/fields/3</c> is read as "an item of fields" across every example.
/// </summary>
public static class DefinitionSchemas
{
    private const int MaxExamples = 3;

    /// <summary>
    /// Infers the properties at <paramref name="pointer"/> from <paramref name="payloads"/>: every node of every payload that matches the pointer (a numeric segment matches every item of a list)
    /// is a parent; a list parent stands for its items. Required = present in every parent (and at least two parents seen); the type is the most frequent one.
    /// </summary>
    public static IReadOnlyList<SchemaProperty> Infer(IEnumerable<JsonNode?> payloads, string? pointer)
    {
        var segments = JsonPointer.Segments(pointer);
        var parents = new List<JsonObject>();
        foreach (var payload in payloads) Collect(payload, segments, 0, parents);

        var stats = new Dictionary<string, (int Present, Dictionary<string, int> Types, List<string> Examples, int Order)>(StringComparer.Ordinal);
        foreach (var parent in parents)
            foreach (var (name, value) in parent)
            {
                if (!stats.TryGetValue(name, out var s)) s = (0, new Dictionary<string, int>(StringComparer.Ordinal), [], stats.Count);
                var type = DefinitionValueTypes.Of(value);
                s.Types[type] = s.Types.GetValueOrDefault(type) + 1;
                if (value is JsonValue && s.Examples.Count < MaxExamples)
                {
                    var text = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
                    if (text.Length <= 80 && !s.Examples.Contains(text)) s.Examples.Add(text);
                }
                stats[name] = (s.Present + 1, s.Types, s.Examples, s.Order);
            }

        return stats
            .Select(p => new SchemaProperty(p.Key, p.Value.Types.OrderByDescending(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal).First().Key,
                parents.Count >= 2 && p.Value.Present == parents.Count, p.Value.Present, parents.Count, p.Value.Examples, null, "inferred"))
            .OrderByDescending(p => p.Required).ThenByDescending(p => p.Present).ThenBy(p => stats[p.Name].Order)
            .ToList();
    }

    private static void Collect(JsonNode? node, IReadOnlyList<string> segments, int at, List<JsonObject> into)
    {
        if (node is null) return;
        if (at == segments.Count)
        {
            if (node is JsonObject o && !DefinitionValueTypes.IsTexts(o)) into.Add(o);
            else if (node is JsonArray items) foreach (var item in items) if (item is JsonObject io && !DefinitionValueTypes.IsTexts(io)) into.Add(io);
            return;
        }
        var segment = segments[at];
        switch (node)
        {
            case JsonObject obj when obj.TryGetPropertyValue(segment, out var child):
                Collect(child, segments, at + 1, into);
                break;
            case JsonArray array when int.TryParse(segment, out _):
                foreach (var item in array) Collect(item, segments, at + 1, into);
                break;
        }
    }

    /// <summary>
    /// The properties a JSON Schema declares at <paramref name="pointer"/>: follows <c>properties</c> by name and <c>items</c> for a numeric segment, resolves local <c>$ref</c>s (<c>#/...</c>)
    /// and the first object branch of a <c>oneOf</c>/<c>anyOf</c>. A list at the pointer answers the properties of its items. Empty when the schema does not reach the pointer.
    /// </summary>
    public static IReadOnlyList<SchemaProperty> FromSchema(JsonNode? schema, string? pointer)
    {
        var node = SchemaAt(schema, schema, JsonPointer.Segments(pointer));
        if (node is JsonObject s && DefinitionValueTypes.OfSchema(s) == DefinitionValueTypes.List) node = Deref(schema, s["items"]);
        if (node is not JsonObject obj || Deref(schema, obj)?["properties"] is not JsonObject properties) return [];
        var required = (Deref(schema, obj)?["required"] as JsonArray)?.Select(r => r?.ToString()).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string?>(StringComparer.Ordinal);
        return properties.Select(p =>
        {
            var ps = Deref(schema, p.Value) as JsonObject;
            var examples = (ps?["enum"] as JsonArray)?.Where(e => e is not null).Take(MaxExamples).Select(e => e!.GetValueKind() == JsonValueKind.String ? e.GetValue<string>() : e.ToJsonString()).ToList() ?? new List<string>();
            return new SchemaProperty(p.Key, DefinitionValueTypes.OfSchema(ps), required.Contains(p.Key), 0, 0, examples, ps?["description"]?.ToString(), "schema");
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

    /// <summary>The declared properties first (a missing type or example filled from the inferred one), then the inferred properties the schema does not name.</summary>
    public static IReadOnlyList<SchemaProperty> Merge(IReadOnlyList<SchemaProperty> declared, IReadOnlyList<SchemaProperty> inferred)
    {
        var seen = inferred.ToDictionary(p => p.Name, StringComparer.Ordinal);
        var merged = declared.Select(d => seen.TryGetValue(d.Name, out var i)
            ? d with { Type = d.Type == DefinitionValueTypes.Empty ? i.Type : d.Type, Present = i.Present, Seen = i.Seen, Examples = d.Examples.Count > 0 ? d.Examples : i.Examples }
            : d).ToList();
        var names = declared.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        merged.AddRange(inferred.Where(i => !names.Contains(i.Name)));
        return merged;
    }
}
