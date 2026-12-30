using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;

namespace PEMS.Web.Definitions;

/// <summary>One part of a definition as the editor knows it: its value now (<paramref name="Node"/>, null when it is not there yet), its value type (from the
/// value, else as its parent declares or uses it) and the properties it can have (of the items, for a list).</summary>
public sealed record PartSchema(JsonNode? Node, string Type, IReadOnlyList<SchemaProperty> Properties)
{
    /// <summary>The property a plain text stands for in this list, or in the list that holds this part.</summary>
    public string? Short { get; init; }

    /// <summary>Whether the names in this object are free (an entry per field, address or key), so a new one is added by name.</summary>
    public bool Keyed { get; init; }

    /// <summary>The value type of a new entry of this object, and the properties of an entry that is an object.</summary>
    public string EntryType { get; init; } = DefinitionValueTypes.Text;
    public IReadOnlyList<SchemaProperty> Entries { get; init; } = [];

    /// <summary>Whether it is a list of plain texts, typed in one form with one in each line; an empty list is what it is declared to be.</summary>
    public bool IsLines => Type == DefinitionValueTypes.List && Short is null
        && (Node is JsonArray { Count: > 0 } ? DefinitionParts.IsPlain(Node) : Properties.Count == 0);

    /// <summary>What the value is for, or an entry of it when the catalog says that.</summary>
    public string? Description { get; init; }

    /// <summary>The model whose fields name the entries (the <c>names</c> of a catalog line): the one its neighbour <c>model</c> says, else empty for the
    /// model of the definition itself; null when the names are free.</summary>
    public string? FieldsOf { get; init; }

    /// <summary>What an entry can be called, when the catalog says it (<c>names</c> as a text).</summary>
    public string? NameHelp { get; init; }

    /// <summary>What nobody changes in the definition of this part.</summary>
    public ReadOnlyPlaces Fixed { get; init; } = ReadOnlyPlaces.None;

    /// <summary>Reads the part at <paramref name="pointer"/> of <paramref name="reference"/> (appKey:kind:key, its open draft or published version); null when
    /// there is no such definition. The schema is the kind's declared one (<see cref="IDefinitionPartSchema"/>, else the catalog) merged with one inferred from
    /// the kind's published definitions.</summary>
    public static async Task<PartSchema?> ReadAsync(IServiceProvider services, ComponentManifestCatalog? catalog, string reference, string pointer,
        string culture, CancellationToken ct)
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
    private readonly JsonNode? _general;   // the same for every definition of the kind: what the others are read by
    private readonly string _kind;
    private readonly bool _stored;
    private readonly string _culture;
    private readonly ReadOnlyPlaces _fixed;
    private readonly Lazy<Dictionary<string, HashSet<string>>> _registered;   // what a part may name, by what the names are of in the catalog

    private static readonly string[] Filled = ["antiforgery", "attributes"];   // the program gives a component these, no definition

    private PartSchemaReader(ComponentManifestCatalog? catalog, string kind, bool stored, JsonNode? current, IReadOnlyList<JsonNode?> examples, JsonNode? root,
        JsonNode? declared, JsonNode? general, string culture, ReadOnlyPlaces places, IServiceProvider services)
    {
        (_catalog, _kind, _stored, _current, _examples, _root, _declared, _general, _culture, _fixed)
            = (catalog, kind, stored, current, examples, root, declared, general, culture, places);
        _registered = new(() => new()
        {
            ["action:"] = services.GetServices<IActionHandler>().Select(h => h.Key).ToHashSet(StringComparer.Ordinal),
            ["source:"] = services.GetServices<IGridDataProvider>().Select(p => p.Key).Concat(services.GetServices<IDataSourceProvider>().Select(p => p.Key))
                .ToHashSet(StringComparer.Ordinal),
            ["component:"] = catalog?.All().Select(c => c.Key).ToHashSet(StringComparer.Ordinal) ?? [],
        });
    }

    // the registered ones: the catalog also has entries that are only a part of a handler or provider, and none for most components
    private SchemaProperty Offered(SchemaProperty property)
        => property.ChoicesIn is { } of && _registered.Value.GetValueOrDefault(of) is { Count: > 0 } known
            ? property with { Choices = known.Order(StringComparer.Ordinal).ToList() } : property;

    /// <summary>Opens a definition; without <paramref name="examples"/> only what the catalog declares and the definition itself says is known.</summary>
    public static async Task<PartSchemaReader?> OpenAsync(IServiceProvider services, ComponentManifestCatalog? catalog, string reference, string culture,
        CancellationToken ct, bool examples = true)
    {
        var (served, version) = await DefinitionEditorPayload.LoadAsync(services.GetRequiredService<IDefinitionService>(), reference, ct);
        if (served is null) return null;
        var (kind, payload) = (served.Summary.Kind, version is (_, _, var held, _) ? held : null);
        var current = DefinitionEditorPayload.Parse(payload);
        // A definition with its sections is compared with the others of its kind; a part or a head with those the engines are served
        var stored = served.Held is null;
        IReadOnlyList<string?> others = [];
        if (examples)
        {
            var db = services.GetRequiredService<PEMSDbContext>();
            others = stored
                ? await db.Definitions.AsNoTracking()
                    .Where(d => d.Kind == kind && d.PublishedVersionId != null)
                    .OrderByDescending(d => d.DefinitionId)
                    .Take(MaxExamples)
                    .Select(d => d.PublishedVersion!.PayloadJson)
                    .ToListAsync(ct)
                : (await WorkbenchRows.SectionsAsync(services, db, ct)).OfKinds([kind]).Take(MaxExamples).Select(d => d.PayloadJson).ToList();
        }
        // A part's own schema first; else the catalog's
        var declared = services.GetServices<IDefinitionPart>().OfType<IDefinitionPartSchema>().FirstOrDefault(k => k.Key == kind)?.Schema;
        return new PartSchemaReader(catalog, kind, stored, current, others.Select(DefinitionEditorPayload.Parse).Append(current).ToList(),
            declared ?? DefinitionCatalog.Root, declared ?? DefinitionCatalog.SchemaFor(kind, current as JsonObject, stored),
            declared ?? DefinitionCatalog.SchemaFor(kind, null, stored), culture, ReadOnlyPlaces.Of(served, version), services);
    }

    public PartSchema At(string pointer)
    {
        var node = JsonPointer.Resolve(_current, pointer);
        var schema = DefinitionSchemas.SchemaAt(_root, _declared, JsonPointer.Segments(pointer)) as JsonObject;
        var properties = PropertiesAt(pointer).Where(p => p.Fits(node as JsonObject)).ToList();
        var type = node is not null ? DefinitionValueTypes.Of(node) : TypeOf(pointer, schema);
        var part = new PartSchema(node, type, properties) { Short = DefinitionParts.ShortOf(_kind, _current, pointer, _stored), Fixed = _fixed,
            Description = DefinitionCatalog.Text((schema?["additionalProperties"] as JsonObject)?["description"] ?? schema?["description"], _culture),
            NameHelp = DefinitionCatalog.Text(schema?["names"] as JsonObject, _culture),
            FieldsOf = Str(schema?["names"]) != "fields" ? null : Str((JsonPointer.Resolve(_current, JsonPointer.Parent(pointer)) as JsonObject)?["model"]) ?? "",
        };
        // what a component is given has the names of its manifest, no free ones
        if (type != DefinitionValueTypes.Object || ComponentOptions(_catalog, _current, pointer) is { Declared.Count: > 0 }) return part;
        var free = schema?["additionalProperties"] is JsonObject;
        if (!free && schema?["properties"] is JsonObject) return part;
        // the entries of an object of free names: like the ones beside them, else as the catalog or the other definitions have them
        var beside = (node as JsonObject)?.Select(p => p.Value).ToList() ?? [];
        var entries = free ? PropertiesAt(JsonPointer.Append(pointer, "*")) : DefinitionSchemas.Infer(beside, "/");
        return part with { Keyed = true, Entries = entries, EntryType = EntryTypeOf(beside, schema, entries, properties) };
    }

    private static string EntryTypeOf(IReadOnlyList<JsonNode?> beside, JsonObject? schema, IReadOnlyList<SchemaProperty> entries,
        IReadOnlyList<SchemaProperty> named)
    {
        if (Most(beside.Select(DefinitionValueTypes.Of)) is { } held) return held;
        var declared = DefinitionValueTypes.OfSchema(schema?["additionalProperties"]);
        if (entries.Count > 0 && declared != DefinitionValueTypes.List) return DefinitionValueTypes.Object;
        return declared != DefinitionValueTypes.Empty ? declared : Most(named.Select(p => p.Type)) ?? DefinitionValueTypes.Text;
    }

    private static string? Most(IEnumerable<string> types)
        => types.Where(t => t != DefinitionValueTypes.Empty).GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault()?.Key;

    // the type of a part that is not there yet: as declared, else as the other definitions have it
    private string TypeOf(string pointer, JsonObject? schema)
    {
        if (JsonPointer.Segments(pointer) is not { Count: > 0 } segments) return DefinitionValueTypes.Object;
        if (DefinitionValueTypes.OfSchema(schema) is var declared && declared != DefinitionValueTypes.Empty) return declared;
        return PropertiesAt(JsonPointer.Parent(pointer)).FirstOrDefault(p => p.Name == segments[^1])?.Type is { } used && used != DefinitionValueTypes.Empty
            ? used : DefinitionValueTypes.Object;
    }

    private IReadOnlyList<SchemaProperty> PropertiesAt(string pointer)
    {
        if (ComponentOptions(_catalog, _current, pointer) is { } options)
            return DefinitionSchemas.Merge(options.Declared.Where(p => !Filled.Contains(p.Name)).ToList(), DefinitionSchemas.Infer([options.Value],
                options.Under));
        var own = DefinitionSchemas.Merge(DefinitionSchemas.FromSchema(_root, _declared, pointer, _culture),
            DefinitionSchemas.Infer(_examples, pointer, new InferOptions(_general, _root, _current, DefinitionCatalog.Discriminators)))
            .Select(Offered).ToList();
        // on a short part of a page stand also the inputs of its component
        return ManifestOf(_catalog, _current, JsonPointer.Segments(pointer)) is { Short: true, Manifest: var manifest }
            ? DefinitionSchemas.Merge(own, [.. DefinitionSchemas.FromSchema(ManifestGroups.Of(manifest, ComponentSettings.InputsKey), "/")
                .Where(p => PartShapes.IsInput(p.Name))])
            : own;
    }

    /// <summary>When the pointer is at or under what a component is given (the <c>settings</c> or <c>inputs</c> of an instance, or an input that stands on a
    /// short part), the manifest's properties at the rest of the pointer, the value they describe, and the rest of the pointer.</summary>
    public static (IReadOnlyList<SchemaProperty> Declared, JsonNode? Value, string Under)? ComponentOptions(ComponentManifestCatalog? catalog,
        JsonNode? payload, string pointer)
    {
        var segments = JsonPointer.Segments(pointer);
        for (var i = 0; i < segments.Count; i++)
        {
            var held = segments[i] is ComponentSettings.SettingsKey or ComponentSettings.InputsKey;
            if (ManifestOf(catalog, payload, segments.Take(i).ToList()) is not { } found || !held && !(found.Short && PartShapes.IsInput(segments[i])))
                continue;
            // the settings and the inputs are two groups, each with the part of the manifest schema it holds
            var rest = JsonPointer.Of(segments.Skip(held ? i + 1 : i));
            return (DefinitionSchemas.FromSchema(ManifestGroups.Of(found.Manifest, held ? segments[i] : ComponentSettings.InputsKey), rest), held
                ? found.Instance[segments[i]] : found.Instance, rest);
        }
        return null;
    }

    // the registered component of the instance at this place, by its name or, for a short part of a page, by what the part shows
    private static (ComponentManifest Manifest, JsonObject Instance, bool Short)? ManifestOf(ComponentManifestCatalog? catalog, JsonNode? payload,
        IReadOnlyList<string> at)
    {
        if (catalog is null || JsonPointer.Resolve(payload, JsonPointer.Of(at)) is not JsonObject instance) return null;
        try
        {
            var written = instance.ContainsKey("component");
            var key = written ? Str(instance["component"])
                : at.Count > 2 && (at[^3] is "parts" or "regions" || at[^2] == "instances") && int.TryParse(at[^1], out var index)
                    && JsonPointer.Resolve(payload, JsonPointer.Of(at.SkipLast(2))) is JsonObject regions
                    ? PartShapes.ComponentAt(regions, at[^2], index) : null;
            return string.IsNullOrEmpty(key) || ComponentTemplate.IsDefinitionRef(key) ? null : (catalog.Get(key), instance, !written);
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException or FormatException) { return null; }
    }
}
