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
/// </summary>
public static class DefinitionCatalog
{
    public const string Resource = "PEMS.Definitions.definition-catalog.json";

    private static readonly Lazy<JsonObject> Document = new(Load);
    private static readonly ConcurrentDictionary<string, JsonNode?> HeadSchemas = new(StringComparer.Ordinal);

    private static JsonObject Load()
    {
        using var stream = typeof(DefinitionCatalog).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The definition catalog '{Resource}' is not embedded in {typeof(DefinitionCatalog).Assembly.GetName().Name}.");
        return JsonNode.Parse(stream) as JsonObject ?? throw new InvalidOperationException("The definition catalog is not a JSON object.");
    }

    /// <summary>The whole catalog: the root every <c>$ref</c> of a schema is resolved in.</summary>
    public static JsonNode Root => Document.Value;

    /// <summary>The section names of each container kind, in the catalog's order (the engines' section table).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Sections { get; } = ReadSections();

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadSections()
    {
        var kinds = Document.Value["kinds"] as JsonObject ?? throw new InvalidOperationException("The definition catalog has no kinds.");
        return kinds.ToDictionary(k => k.Key,
            k => (IReadOnlyList<string>)((k.Value as JsonObject)?["properties"] as JsonObject ?? throw new InvalidOperationException($"The kind '{k.Key}' of the definition catalog has no sections."))
                .Select(p => p.Key).ToList(),
            StringComparer.Ordinal);
    }

    /// <summary>The property names that tell two parts of the same place apart (handler, provider, component, kind, type): examples are narrowed to the ones that agree with the edited part.</summary>
    public static IReadOnlyList<string> Discriminators { get; } =
        (Document.Value["discriminators"] as JsonArray)?.Select(d => d?.ToString()).Where(d => !string.IsNullOrEmpty(d)).Select(d => d!).ToList() ?? [];

    /// <summary>The schema of a container kind as it is stored (its sections); null for another kind.</summary>
    public static JsonNode? Schema(string kind) => (Document.Value["kinds"] as JsonObject)?[kind];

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
        if ((Document.Value["heads"] as JsonObject)?[kind]?.ToString() is not { Length: > 0 } container || Schema(container)?["properties"] is not JsonObject sections) return null;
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
    /// document (a flat model, screen or module, a record type, a workflow). Null when the catalog declares nothing for it (a page, a form, an action: learned from the published definitions).
    /// </summary>
    public static JsonNode? SchemaFor(string kind, JsonObject? document)
        => document is not null && DefinitionSections.IsContainerKind(kind) && DefinitionSections.IsSectioned(kind, document) ? Schema(kind) : HeadSchema(kind);

    /// <summary>A description of the catalog in the language asked: a <c>{ fa, en }</c> map (the language, then en, then fa) or a plain text.</summary>
    public static string? Text(JsonNode? node, string? culture) => node switch
    {
        JsonObject o => new[] { culture, "en", "fa" }.Where(c => c is not null).Select(c => o[c!]).OfType<JsonValue>()
            .Select(v => v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => null,
    };
}
