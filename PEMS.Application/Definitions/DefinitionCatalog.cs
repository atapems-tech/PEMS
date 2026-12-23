using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One section of a container kind as the catalog declares it: its name, its description in fa and en, and whether it holds definitions by key (a member section).</summary>
public sealed record CatalogSection(string Name, string DescriptionEn, string DescriptionFa, bool Members);

/// <summary>
/// SCRUM-1358: the one catalog of the four definition kinds, the embedded document <c>definition-catalog.json</c> next to this file. It is read by the engines and by the definition editor:
/// <list type="bullet">
/// <item>the engines take the section names of every container kind, in their order, from it (<see cref="DefinitionSections.Sections"/> is <see cref="Sections"/>), so a section exists in one place;</item>
/// <item>the editor takes the schema of a stored container (<see cref="Schema"/>), the schema of the old document a container gives back as its head (<see cref="HeadSchema"/>, made from the
/// container schema by the mapping table <see cref="DefinitionSections.Heads"/>, so an input is described once), the names by which the examples of a part are narrowed
/// (<see cref="Discriminators"/>: a handler's parameters are learned from the definitions of the same handler) and the descriptions in fa and en.</item>
/// </list>
/// The schema is partial on purpose: what it does not name is learned from the published definitions (<see cref="DefinitionSchemas.Infer(IEnumerable{JsonNode?}, string?, InferOptions?)"/>), so an
/// input a shipped definition uses reaches the editor with no edit here; a line here adds its description, its type and its place before any definition uses it. Nothing here names a module or a model.
/// <para>SCRUM-1362: <c>inputs</c> is the one place an engine input is declared. Each entry is the inputs of one engine part by its key (<c>action:file.upload</c>, <c>source:record-object</c>,
/// <c>flow.transition</c>, <c>gate</c>): the engine part checks a name against it (<see cref="Inputs"/>, <see cref="CatalogInputs"/>), and the editor shows the same lines: a schema of
/// <c>kinds</c> or <c>documents</c> refers to an entry by <c>$ref</c>, and a property with <c>select { by, in }</c> takes the entry of the part's own handler or provider
/// (<see cref="Specialise"/>). An entry may <c>include</c> other entries (a flow effect includes the notify inputs), so a shared input is written once.</para>
/// </summary>
public static class DefinitionCatalog
{
    public const string Resource = "PEMS.Definitions.definition-catalog.json";

    private static readonly Lazy<JsonObject> Loaded = new(Load);
    private static readonly ConcurrentDictionary<string, JsonNode?> HeadSchemas = new(StringComparer.Ordinal);

    private static JsonObject Load()
    {
        using var stream = typeof(DefinitionCatalog).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The definition catalog '{Resource}' is not embedded in {typeof(DefinitionCatalog).Assembly.GetName().Name}.");
        var root = JsonNode.Parse(stream) as JsonObject ?? throw new InvalidOperationException("The definition catalog is not a JSON object.");
        if (root["inputs"] is JsonObject inputs)
        {
            var done = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in inputs.Select(p => p.Key).ToList()) Include(inputs, key, done, 0);
        }
        return root;
    }

    // SCRUM-1362: an entry that includes others gets their lines after its own (once, at load), so a $ref to it and CatalogInputs see every input of the part
    private static void Include(JsonObject inputs, string key, HashSet<string> done, int depth)
    {
        if (depth > 8) throw new InvalidOperationException($"The inputs of '{key}' include each other in a circle.");
        if (inputs[key] is not JsonObject entry) throw new InvalidOperationException($"The definition catalog declares no inputs for '{key}'.");
        if (!done.Add(key) || entry["include"] is not JsonArray include) return;
        if (entry["properties"] is not JsonObject properties) entry["properties"] = properties = new JsonObject();
        foreach (var other in include.Select(i => i?.ToString()).Where(i => !string.IsNullOrEmpty(i)).Select(i => i!).ToList())
        {
            Include(inputs, other, done, depth + 1);
            foreach (var (name, line) in (inputs[other] as JsonObject)?["properties"] as JsonObject ?? new JsonObject())
                if (!properties.ContainsKey(name)) properties[name] = line?.DeepClone();
        }
    }

    private static readonly ConcurrentDictionary<string, CatalogInputs> InputSets = new(StringComparer.Ordinal);

    /// <summary>SCRUM-1362: the keys of every engine part the catalog declares inputs for.</summary>
    public static IReadOnlyList<string> InputKeys { get; } = (Loaded.Value["inputs"] as JsonObject)?.Select(p => p.Key).ToList() ?? [];

    /// <summary>Whether the catalog declares inputs for <paramref name="key"/>.</summary>
    public static bool HasInputs(string key) => (Loaded.Value["inputs"] as JsonObject)?[key] is JsonObject;

    /// <summary>
    /// SCRUM-1362: the inputs of the engine part <paramref name="key"/> (name, type, required, default, description). The engines check their inputs against it, so the catalog is the one
    /// place an input is declared. A key the catalog does not declare is a programming error: it throws, and the guard test asks every key the engines name.
    /// </summary>
    public static CatalogInputs Inputs(string key) => InputSets.GetOrAdd(key, static k =>
    {
        if ((Loaded.Value["inputs"] as JsonObject)?[k] is not JsonObject entry)
            throw new InvalidOperationException($"The definition catalog declares no inputs for '{k}': add the entry to inputs of definition-catalog.json.");
        var required = (entry["required"] as JsonArray)?.Select(r => r?.ToString()).ToHashSet(StringComparer.Ordinal) ?? [];
        return new CatalogInputs(k, (entry["properties"] as JsonObject ?? new JsonObject()).Select(p =>
        {
            var line = p.Value as JsonObject;
            return new CatalogInput(p.Key, DefinitionValueTypes.OfSchema(Resolve(line)), required.Contains(p.Key) || line?["required"] is JsonValue rv && rv.TryGetValue<bool>(out var must) && must,
                line?["default"]?.DeepClone(), Text(line?["description"], "en") ?? "", Text(line?["description"], "fa") ?? "");
        }));
    });

    // follows a local $ref inside the catalog, at most eight times
    private static JsonNode? Resolve(JsonNode? node)
    {
        for (var hop = 0; hop < 8 && node is JsonObject o && o["$ref"] is JsonValue r && r.GetValueKind() == JsonValueKind.String && r.GetValue<string>() is { Length: > 0 } reference && reference[0] == '#'; hop++)
            node = JsonPointer.Resolve(Loaded.Value, reference[1..]);
        return node;
    }

    /// <summary>
    /// SCRUM-1362: <paramref name="schema"/> made exact for <paramref name="document"/>: a property that carries <c>select { by, in }</c> becomes the inputs entry <c>in + document[by]</c>
    /// (the <c>parameters</c> of an action whose <c>handler</c> is <c>file.upload</c> become <c>inputs["action:file.upload"]</c>), also inside the items of a list (each item under its index).
    /// The schema itself is answered when nothing is selected. Nothing here knows a handler or a provider: the names come from the document and the catalog.
    /// </summary>
    public static JsonNode? Specialise(JsonNode? schema, JsonNode? document)
    {
        var changed = false;
        var exact = Exact(schema, document, 0, ref changed);
        return changed ? exact : schema;
    }

    private static JsonNode? Exact(JsonNode? schema, JsonNode? document, int depth, ref bool changed)
    {
        if (depth > 12 || document is not JsonObject values || Resolve(schema) is not JsonObject declared || declared["properties"] is not JsonObject properties) return schema;
        JsonObject? copy = null;
        foreach (var (name, line) in properties)
        {
            if (!values.TryGetPropertyValue(name, out var value) || value is null) continue;
            var target = line;
            var replaced = false;
            if (Resolve(line) is JsonObject l && l["select"] is JsonObject select && select["by"]?.ToString() is { Length: > 0 } by
                && values[by] is JsonValue chosen && chosen.GetValueKind() == JsonValueKind.String
                && (Loaded.Value["inputs"] as JsonObject)?[select["in"]?.ToString() + chosen.GetValue<string>()] is JsonObject entry)
            {
                target = entry;
                replaced = true;
            }
            var inner = false;
            JsonNode? exact;
            if (value is JsonArray items && Resolve(target) is JsonObject list && list["items"] is { } item)
            {
                JsonObject? each = null;
                for (var i = 0; i < items.Count; i++)
                {
                    var one = false;
                    var exactItem = Exact(item, items[i], depth + 1, ref one);
                    if (one) (each ??= new JsonObject())[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = exactItem?.DeepClone();
                }
                exact = target;
                if (each is not null)
                {
                    var listed = (JsonObject)list.DeepClone();
                    listed["properties"] = each;
                    exact = listed;
                    inner = true;
                }
            }
            else exact = Exact(target, value, depth + 1, ref inner);
            if (!replaced && !inner) continue;
            copy ??= (JsonObject)declared.DeepClone();
            var written = exact?.Parent is null && !ReferenceEquals(exact, target) ? exact : exact?.DeepClone();
            if (replaced && written is JsonObject w && line is JsonObject own && own["description"] is { } described && !w.ContainsKey("description")) w["description"] = described.DeepClone();
            ((JsonObject)copy["properties"]!)[name] = written;
            changed = true;
        }
        return copy ?? schema;
    }

    /// <summary>The whole catalog: the root every <c>$ref</c> of a schema is resolved in.</summary>
    public static JsonNode Root => Loaded.Value;

    /// <summary>The section names of each container kind, in the catalog's order (the engines' section table).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Sections { get; } = ReadSections();

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadSections()
    {
        var kinds = Loaded.Value["kinds"] as JsonObject ?? throw new InvalidOperationException("The definition catalog has no kinds.");
        return kinds.ToDictionary(k => k.Key,
            k => (IReadOnlyList<string>)((k.Value as JsonObject)?["properties"] as JsonObject ?? throw new InvalidOperationException($"The kind '{k.Key}' of the definition catalog has no sections."))
                .Select(p => p.Key).ToList(),
            StringComparer.Ordinal);
    }

    /// <summary>The property names that tell two parts of the same place apart (handler, provider, component, kind, type): examples are narrowed to the ones that agree with the edited part.</summary>
    public static IReadOnlyList<string> Discriminators { get; } =
        (Loaded.Value["discriminators"] as JsonArray)?.Select(d => d?.ToString()).Where(d => !string.IsNullOrEmpty(d)).Select(d => d!).ToList() ?? [];

    /// <summary>The schema of a container kind as it is stored (its sections); null for another kind.</summary>
    public static JsonNode? Schema(string kind) => (Loaded.Value["kinds"] as JsonObject)?[kind];

    /// <summary>The sections of a container kind with their descriptions; empty for another kind.</summary>
    public static IReadOnlyList<CatalogSection> SectionsOf(string kind)
        => (Schema(kind)?["properties"] as JsonObject)?.Select(p => new CatalogSection(p.Key, Text(p.Value?["description"], "en") ?? "", Text(p.Value?["description"], "fa") ?? "",
            (p.Value as JsonObject)?["$ref"]?.ToString() == "#/definitions/members")).ToList() ?? [];

    /// <summary>
    /// The schema of the old document of <paramref name="oldKind"/> (record-type, model, workflow, screen, module) that a container gives back as its head: each old property with the schema of the
    /// place the mapping table keeps it in. Null for a kind no container heads.
    /// </summary>
    public static JsonNode? HeadSchema(string oldKind) => HeadSchemas.GetOrAdd(oldKind, static kind =>
    {
        if ((Loaded.Value["heads"] as JsonObject)?[kind]?.ToString() is not { Length: > 0 } container || Schema(container)?["properties"] is not JsonObject sections) return null;
        if (!DefinitionSections.Heads.TryGetValue(kind, out var rows)) return null;
        if (rows is null) return sections[container]?.DeepClone();   // a screen: every property of its head section is the old screen's
        var properties = new JsonObject();
        foreach (var (name, (section, property)) in rows)
        {
            var place = property is null ? sections[section] : (sections[section] as JsonObject)?["properties"]?[property];
            properties[name] = place?.DeepClone() ?? new JsonObject();
        }
        return new JsonObject { ["type"] = "object", ["properties"] = properties };
    });

    /// <summary>
    /// The declared schema of the document the editor shows for <paramref name="kind"/>: a stored container's sections when <paramref name="document"/> is sectioned, else the head's old
    /// document (a flat model, screen or module, a record type, a workflow), else the document of <c>documents</c> (SCRUM-1362: an action, a data source, a page, a component, a route
    /// table, a permission set) made exact for this document (<see cref="Specialise"/>). Null when the catalog declares nothing for it (a form: learned from the published definitions).
    /// </summary>
    public static JsonNode? SchemaFor(string kind, JsonObject? document)
        => document is not null && DefinitionSections.IsContainerKind(kind) && DefinitionSections.IsSectioned(kind, document) ? Schema(kind)
            : HeadSchema(kind) ?? Specialise((Loaded.Value["documents"] as JsonObject)?[kind], document);

    /// <summary>A description of the catalog in the language asked: a <c>{ fa, en }</c> map (the language, then en, then fa) or a plain text.</summary>
    public static string? Text(JsonNode? node, string? culture) => node switch
    {
        JsonObject o => new[] { culture, "en", "fa" }.Where(c => c is not null).Select(c => o[c!]).OfType<JsonValue>()
            .Select(v => v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => null,
    };
}
