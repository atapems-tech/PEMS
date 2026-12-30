using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Definitions;

/// <summary>The one catalog of the four definition kinds, the embedded document <c>definition-catalog.json</c> next to this file. It is read by the engines and
/// by the definition editor.</summary>
public static class DefinitionCatalog
{
    public const string Resource = "PEMS.Definitions.definition-catalog.json";

    private static readonly Lazy<JsonObject> Loaded = new(Load);
    private static readonly ConcurrentDictionary<string, JsonNode?> HeadSchemas = new(StringComparer.Ordinal);

    // the inputs of what a part names (its handler, provider or component) stand on the part itself
    private const string Inline = "inline";

    private static JsonObject Load()
    {
        using var stream = typeof(DefinitionCatalog).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The definition catalog '{Resource}' is not embedded in "
                + $"{typeof(DefinitionCatalog).Assembly.GetName().Name}.");
        var root = JsonNode.Parse(stream) as JsonObject ?? throw new InvalidOperationException("The definition catalog is not a JSON object.");
        if (root["inputs"] is JsonObject inputs)
        {
            var done = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in inputs.Select(p => p.Key).ToList()) Include(inputs, key, done, 0);
        }
        return root;
    }

    // an entry that includes others gets their lines after its own (once, at load), so a $ref to it and CatalogInputs see every input of the part
    private static void Include(JsonObject inputs, string key, HashSet<string> done, int depth)
    {
        if (depth > 8) throw new InvalidOperationException($"The inputs of '{key}' include each other in a circle.");
        if (inputs[key] is not JsonObject entry) throw new InvalidOperationException($"The definition catalog declares no inputs for '{key}'.");
        if (!done.Add(key) || entry["include"] is not JsonArray include) return;
        if (entry["properties"] is not JsonObject properties) entry["properties"] = properties = new JsonObject();
        foreach (var other in include.Select(i => i?.ToString()).Where(i => !string.IsNullOrEmpty(i)).Select(i => i!).ToList())
        {
            Include(inputs, other, done, depth + 1);
            if (entry[Inline] is null && inputs[other]?[Inline] is { } inline) entry[Inline] = inline.DeepClone();
            foreach (var (name, line) in (inputs[other] as JsonObject)?["properties"] as JsonObject ?? new JsonObject())
                if (!properties.ContainsKey(name)) properties[name] = line?.DeepClone();
        }
    }

    private static readonly ConcurrentDictionary<string, CatalogInputs> InputSets = new(StringComparer.Ordinal);

    /// <summary>The keys of every engine part the catalog declares inputs for.</summary>
    public static IReadOnlyList<string> InputKeys { get; } = (Loaded.Value["inputs"] as JsonObject)?.Select(p => p.Key).ToList() ?? [];

    /// <summary>The inputs of the engine part <paramref name="key"/> (name, type, required, default, description). The engines check their inputs against it,
    /// so the catalog is the one place an input is declared.</summary>
    public static CatalogInputs Inputs(string key) => InputSets.GetOrAdd(key, static k =>
    {
        if ((Loaded.Value["inputs"] as JsonObject)?[k] is not JsonObject entry)
            throw new InvalidOperationException($"The definition catalog declares no inputs for '{k}': add the entry to inputs of definition-catalog.json.");
        var required = (entry["required"] as JsonArray)?.Select(r => r?.ToString()).ToHashSet(StringComparer.Ordinal) ?? [];
        return new CatalogInputs(k, (entry["properties"] as JsonObject ?? new JsonObject()).Select(p =>
        {
            var (line, whole) = (p.Value as JsonObject, Resolve(p.Value));
            string Said(string culture) => Text(line?["description"] ?? (whole as JsonObject)?["description"], culture) ?? "";
            return new CatalogInput(p.Key, DefinitionValueTypes.OfSchema(whole), required.Contains(p.Key) || On(line?["required"]),
                line?["default"]?.DeepClone(), Said("en"), Said("fa"));
        }));
    });

    // follows a local $ref inside the catalog, at most eight times
    private static JsonNode? Resolve(JsonNode? node)
    {
        for (var hop = 0; hop < 8 && node is JsonObject o && Str(o["$ref"]) is { Length: > 0 } reference && reference[0] == '#'; hop++)
            node = JsonPointer.Resolve(Loaded.Value, reference[1..]);
        return node;
    }

    public static JsonNode? Specialise(JsonNode? schema, JsonNode? document)
    {
        var changed = false;
        var exact = Exact(schema, document, 0, ref changed);
        return changed ? exact : schema;
    }

    private const int MaxDepth = 24;

    private static JsonNode? Exact(JsonNode? schema, JsonNode? document, int depth, ref bool changed)
    {
        if (depth > MaxDepth || document is not JsonObject values || Resolve(schema) is not JsonObject declared) return schema;
        var (properties, others) = (declared["properties"] as JsonObject, declared["additionalProperties"] as JsonObject);
        JsonObject? copy = null;
        JsonObject Written()
        {
            copy ??= (JsonObject)declared.DeepClone();
            if (copy["properties"] is not JsonObject written) copy["properties"] = written = new JsonObject();
            return written;
        }
        // an entry that is written with a part for those inputs has them there
        var apart = properties?.Any(p => p.Value?["select"] is not null && values[p.Key] is not null) == true;
        foreach (var (name, line) in (apart ? null : Named(declared[Inline] as JsonObject, values))?["properties"] as JsonObject ?? new JsonObject())
        {
            if (properties?.ContainsKey(name) == true) continue;
            Written()[name] = line?.DeepClone();
            changed = true;
        }
        foreach (var (name, value) in values)
        {
            if (value is null || (Of(copy?["properties"], name) ?? Of(properties, name) ?? others) is not { } line) continue;
            var chosen = Chosen(line, values);
            var target = chosen ?? line;
            var inner = false;
            var exact = value is JsonArray items && Resolve(target) is JsonObject list && list["items"] is { } item
                ? ExactItems(target, list, item, items, depth, ref inner) : Exact(target, value, depth + 1, ref inner);
            if (chosen is null && !inner) continue;
            var written = exact?.Parent is null && !ReferenceEquals(exact, target) ? exact : exact?.DeepClone();
            if (chosen is not null && written is JsonObject w && line is JsonObject own && own["description"] is { } described && !w.ContainsKey("description"))
                w["description"] = described.DeepClone();
            Written()[name] = written;
            changed = true;
        }
        return copy ?? schema;
    }

    private static JsonNode? Of(JsonNode? properties, string name) => (properties as JsonObject)?[name];

    // the inputs of the handler, provider or component a part names; without a name, of the one its values stand for, else of the usual one
    private static JsonObject? Named(JsonObject? inline, JsonObject values)
        => inline is null || (Str(values[inline["by"]?.ToString() ?? ""]) ?? Str((inline["when"] as JsonObject)?.FirstOrDefault(w => values[w.Key] is not null).Value)
            ?? Str(inline["else"])) is not { } named ? null : (Loaded.Value["inputs"] as JsonObject)?[inline["in"]?.ToString() + named] as JsonObject;

    // the inputs a line with select takes for the value the document chose; null when it has none
    private static JsonObject? Chosen(JsonNode? line, JsonObject values)
        => Resolve(line) is JsonObject l && l["select"] is JsonObject select && select["by"]?.ToString() is { Length: > 0 } by
            && Str(values[by]) is { } chosen ? (Loaded.Value["inputs"] as JsonObject)?[select["in"]?.ToString() + chosen] as JsonObject : null;

    // a list whose items differ gets a schema for each of those items, by its place
    private static JsonNode? ExactItems(JsonNode? target, JsonObject list, JsonNode item, JsonArray items, int depth, ref bool changed)
    {
        JsonObject? each = null;
        for (var i = 0; i < items.Count; i++)
        {
            var one = false;
            var exactItem = Exact(item, items[i], depth + 1, ref one);
            if (one) (each ??= new JsonObject())[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = exactItem?.DeepClone();
        }
        if (each is null) return target;
        var listed = (JsonObject)list.DeepClone();
        listed["properties"] = each;
        changed = true;
        return listed;
    }

    /// <summary>The whole catalog: the root every <c>$ref</c> of a schema is resolved in.</summary>
    public static JsonNode Root => Loaded.Value;

    /// <summary>The section names of each container kind, in the catalog's order (the engines' section table).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Sections { get; } = ReadSections();

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadSections()
    {
        var kinds = Loaded.Value["kinds"] as JsonObject ?? throw new InvalidOperationException("The definition catalog has no kinds.");
        return kinds.ToDictionary(k => k.Key,
            k => (IReadOnlyList<string>)((k.Value as JsonObject)?["properties"] as JsonObject
                ?? throw new InvalidOperationException($"The kind '{k.Key}' of the definition catalog has no sections."))
                .Select(p => p.Key).ToList(),
            StringComparer.Ordinal);
    }

    /// <summary>The property names that tell two parts of the same place apart (handler, provider, component, kind, type): examples are narrowed to the ones
    /// that agree with the edited part.</summary>
    public static IReadOnlyList<string> Discriminators { get; } =
        (Loaded.Value["discriminators"] as JsonArray)?.Select(d => d?.ToString()).Where(d => !string.IsNullOrEmpty(d)).Select(d => d!).ToList() ?? [];

    /// <summary>The schema of a container kind as it is stored (its sections); null for another kind.</summary>
    public static JsonNode? Schema(string kind) => (Loaded.Value["kinds"] as JsonObject)?[kind];

    /// <summary>The schema of the head the engines read as <paramref name="head"/> (model, flow, screen, module): each property with the schema of the
    /// place it stands in. Null for anything else.</summary>
    public static JsonNode? HeadSchema(string head) => HeadSchemas.GetOrAdd(head, static kind =>
    {
        if (!DefinitionSections.Heads.TryGetValue(kind, out var rows) || Schema(kind)?["properties"] is not JsonObject sections) return null;
        if (rows is null) return sections[kind]?.DeepClone();
        var properties = new JsonObject();
        foreach (var (name, (section, property)) in rows)
        {
            var place = property is null ? sections[section] : (sections[section] as JsonObject)?["properties"]?[property];
            properties[name] = place?.DeepClone() ?? new JsonObject();
        }
        return new JsonObject { ["type"] = "object", ["properties"] = properties };
    });

    /// <summary>The declared schema of the document the editor shows for <paramref name="kind"/>: with <paramref name="stored"/> the definition with all its
    /// sections, otherwise its head or a part. Null when the catalog declares nothing for it (a form: learned from the published definitions).</summary>
    public static JsonNode? SchemaFor(string kind, JsonObject? document, bool stored)
        => Specialise((stored ? Schema(kind) : null) ?? HeadSchema(kind) ?? (Loaded.Value["documents"] as JsonObject)?[kind], document);

    /// <summary>A handler or provider as a choice: its key, then what the catalog says it does.</summary>
    public static TranslatableText WordsOf(string group, string key)
        => (Loaded.Value["inputs"] as JsonObject)?[group + key]?["description"] is { } said
            ? TranslatableText.Of(("en", $"{key}: {Text(said, "en")}"), ("fa", $"{key}: {Text(said, "fa")}")) : TranslatableText.Literal(key);

    /// <summary>The tab of the definition editor a section of a kind is shown in (its <c>tab</c>); null when the catalog names none.</summary>
    public static string? TabOf(string kind, string section) => Str((Schema(kind)?["properties"] as JsonObject)?[section]?["tab"]);

    /// <summary>A description of the catalog in the language asked: a <c>{ fa, en }</c> map (the language, then en, then fa) or a plain text.</summary>
    public static string? Text(JsonNode? node, string? culture) => node switch
    {
        JsonObject o => new[] { culture, "en", "fa" }.OfType<string>().Select(c => Word(o[c])).FirstOrDefault(t => t is not null),
        _ => Str(node),
    };
}
