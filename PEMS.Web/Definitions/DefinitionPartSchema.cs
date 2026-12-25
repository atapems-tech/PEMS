using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;

namespace PEMS.Web.Definitions;

/// <summary>
/// One part of a definition as the editor knows it: its value now (<paramref name="Node"/>, null when it is not there yet), its value type (from the value, else as its parent declares or uses it)
/// and the properties it can have (of the items, for a list).
/// </summary>
public sealed record PartSchema(JsonNode? Node, string Type, IReadOnlyList<SchemaProperty> Properties)
{
    /// <summary>The property a plain text stands for in this list, or in the list that holds this part.</summary>
    public string? Short { get; init; }

    /// <summary>Whether the names in this object are free (an entry per field, address or key), so a new one is added by name.</summary>
    public bool Keyed { get; init; }

    /// <summary>The value type of a new entry of this object, and the properties of an entry that is an object.</summary>
    public string EntryType { get; init; } = DefinitionValueTypes.Text;
    public IReadOnlyList<SchemaProperty> Entries { get; init; } = [];

    /// <summary>
    /// Reads the part at <paramref name="pointer"/> of <paramref name="reference"/> (appKey:kind:key, its open draft or published version); null when there is no such definition. The schema is the
    /// kind's declared one (<see cref="IDefinitionKindSchema"/>, else the catalog) merged with one inferred from the kind's published definitions; under the settings or inputs of a component
    /// instance it is the manifest of that component.
    /// </summary>
    public static async Task<PartSchema?> ReadAsync(IServiceProvider services, ComponentManifestCatalog? catalog, string reference, string pointer, string culture, CancellationToken ct)
        => await PartSchemaReader.OpenAsync(services, catalog, reference, culture, ct) is { } reader ? reader.At(pointer) : null;
}

/// <summary>Reads the schema of any part of one opened definition; the examples are read once.</summary>
public sealed class PartSchemaReader
{
    /// <summary>How many published definitions of a kind the inference reads (the most recently changed first).</summary>
    public const int MaxExamples = 400;

    private readonly ComponentManifestCatalog? _catalog;
    private readonly JsonNode? _current;
    private readonly IReadOnlyList<JsonNode?> _examples;
    private readonly JsonNode? _root;
    private readonly JsonNode? _declared;
    private readonly string _kind;
    private readonly string _culture;

    private PartSchemaReader(ComponentManifestCatalog? catalog, string kind, JsonNode? current, IReadOnlyList<JsonNode?> examples, JsonNode? root, JsonNode? declared, string culture)
        => (_catalog, _kind, _current, _examples, _root, _declared, _culture) = (catalog, kind, current, examples, root, declared, culture);

    public static async Task<PartSchemaReader?> OpenAsync(IServiceProvider services, ComponentManifestCatalog? catalog, string reference, string culture, CancellationToken ct)
    {
        var (served, version) = await DefinitionEditorPayload.LoadAsync(services.GetRequiredService<IDefinitionService>(), reference, ct);
        if (served is null) return null;
        var (kind, payload) = (served.Summary.Kind, version is (_, _, var held, _) ? held : null);
        var current = DefinitionEditorPayload.Parse(payload);
        var db = services.GetRequiredService<PEMSDbContext>();
        // SCRUM-1316: a container is compared with the other containers of its kind; any other definition with the definitions of its kind as they are served, the ones the
        // stored containers give included (their own rows are archived)
        var examples = payload is not null && DefinitionSections.IsStoredContainer(kind, payload)
            ? await db.Definitions.AsNoTracking()
                .Where(d => d.Kind == kind && d.PublishedVersionId != null)
                .OrderByDescending(d => d.DefinitionId)
                .Take(MaxExamples)
                .Select(d => d.PublishedVersion!.PayloadJson)
                .ToListAsync(ct)
            : (await PEMS.Persistence.Services.DefinitionStore.PublishedOfKindsAsync(db, await WorkbenchRows.SectionsAsync(services, db, ct), [kind], ct))
                .Take(MaxExamples).Select(d => d.PayloadJson).ToList();
        // SCRUM-1358: a kind's own schema first; else the catalog (the sections of a stored container, or the old document its head gives back). The catalog also tells the keyed places
        // (every entry is an example) and the names by which the examples are narrowed to the parts like the edited one (the same handler, provider, type).
        var declared = services.GetServices<IDefinitionKind>().OfType<IDefinitionKindSchema>().FirstOrDefault(k => k.Key == kind)?.Schema;
        return new PartSchemaReader(catalog, kind, current, examples.Select(DefinitionEditorPayload.Parse).Append(current).ToList(), declared ?? DefinitionCatalog.Root,
            declared ?? DefinitionCatalog.SchemaFor(kind, current as JsonObject), culture);
    }

    /// <summary>The part at <paramref name="pointer"/>.</summary>
    public PartSchema At(string pointer)
    {
        var node = JsonPointer.Resolve(_current, pointer);
        var schema = DefinitionSchemas.SchemaAt(_root, _declared, JsonPointer.Segments(pointer)) as JsonObject;
        var properties = PropertiesAt(pointer);
        var type = node is not null ? DefinitionValueTypes.Of(node) : TypeOf(pointer, schema);
        var part = new PartSchema(node, type, properties) { Short = DefinitionParts.ShortOf(_kind, _current, pointer) };
        if (type != DefinitionValueTypes.Object) return part;
        var free = schema?["additionalProperties"] is JsonObject;
        if (!free && schema?["properties"] is JsonObject) return part;
        // the entries of an object of free names: like the ones beside them, else as the catalog or the other definitions have them
        var beside = (node as JsonObject)?.Select(p => p.Value).ToList() ?? [];
        var entries = free ? PropertiesAt(JsonPointer.Append(pointer, "*")) : DefinitionSchemas.Infer(beside, "/");
        return part with { Keyed = true, Entries = entries, EntryType = EntryTypeOf(beside, schema, entries, properties) };
    }

    private static string EntryTypeOf(IReadOnlyList<JsonNode?> beside, JsonObject? schema, IReadOnlyList<SchemaProperty> entries, IReadOnlyList<SchemaProperty> named)
    {
        if (Most(beside.Select(DefinitionValueTypes.Of)) is { } held) return held;
        if (entries.Count > 0) return DefinitionValueTypes.Object;
        var declared = DefinitionValueTypes.OfSchema(schema?["additionalProperties"]);
        return declared != DefinitionValueTypes.Empty ? declared : Most(named.Select(p => p.Type)) ?? DefinitionValueTypes.Text;
    }

    private static string? Most(IEnumerable<string> types)
        => types.Where(t => t != DefinitionValueTypes.Empty).GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;

    // the type of a part that is not there yet: as declared, else as the other definitions have it
    private string TypeOf(string pointer, JsonObject? schema)
    {
        if (JsonPointer.Segments(pointer) is not { Count: > 0 } segments) return DefinitionValueTypes.Object;
        if (DefinitionValueTypes.OfSchema(schema) is var declared && declared != DefinitionValueTypes.Empty) return declared;
        return PropertiesAt(JsonPointer.Parent(pointer)).FirstOrDefault(p => p.Name == segments[^1])?.Type is { } used && used != DefinitionValueTypes.Empty ? used : DefinitionValueTypes.Object;
    }

    private IReadOnlyList<SchemaProperty> PropertiesAt(string pointer)
        => ComponentOptions(_catalog, _current, pointer) is { } options ? DefinitionSchemas.Merge(options.Declared, DefinitionSchemas.Infer([options.Value], options.Under))
            : DefinitionSchemas.Merge(DefinitionSchemas.FromSchema(_root, _declared, pointer, _culture),
                DefinitionSchemas.Infer(_examples, pointer, new InferOptions(_declared, _root, _current, DefinitionCatalog.Discriminators)));

    /// <summary>
    /// When the pointer is at or under the <c>options</c> of a component instance (an object whose <c>component</c> names a registered component), the manifest's properties at the rest of the pointer,
    /// the options value, and the rest of the pointer under the options. A component definition (<c>def:</c>) or an unknown key has no manifest here (null: the kind's schema is used).
    /// </summary>
    public static (IReadOnlyList<SchemaProperty> Declared, JsonNode? Value, string Under)? ComponentOptions(ComponentManifestCatalog? catalog, JsonNode? payload, string pointer)
    {
        if (catalog is null) return null;
        var segments = JsonPointer.Segments(pointer);
        var node = payload;
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i] is ComponentSettings.SettingsKey or ComponentSettings.InputsKey && node is JsonObject instance && instance["component"] is JsonValue c && c.GetValueKind() == JsonValueKind.String
                && c.GetValue<string>() is { Length: > 0 } key && !ComponentTemplate.IsDefinitionRef(key))
            {
                ComponentManifest manifest;
                try { manifest = catalog.Get(key); }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException) { return null; }
                var rest = JsonPointer.Of(segments.Skip(i + 1));
                // SCRUM-1217: the settings and the inputs are two groups, each with the part of the manifest schema it holds
                return (DefinitionSchemas.FromSchema(ManifestGroups.Of(manifest, segments[i]), rest), instance[segments[i]], rest);
            }
            node = JsonPointer.Resolve(node, JsonPointer.Of([segments[i]]));
        }
        return null;
    }
}
