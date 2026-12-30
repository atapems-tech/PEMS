using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Components;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.Manifest;

/// <summary>Builds <see cref="ComponentManifest"/> from a component type: attribute metadata plus the JSON Schema of its parameters (System.Text.Json
/// schema exporter, no extra library).</summary>
public static class ComponentManifestGenerator
{
    private static readonly JsonSerializerOptions SchemaOptions = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(PemsJson.Options) { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
        o.TypeInfoResolver = new DefaultJsonTypeInfoResolver();
        o.MakeReadOnly();
        return o;
    }

    private static readonly JsonNode TextSchema =
        JsonNode.Parse("""{"oneOf":[{"type":"string"},{"type":"object","minProperties":1,"additionalProperties":{"type":"string"}}]}""")!;

    /// <summary>A value read as its text (<see cref="ValueAsText"/>): written as a text, a number or yes/no.</summary>
    private static readonly JsonNode ValueSchema = JsonNode.Parse("""{"type":["string","number","boolean","null"]}""")!;

    public static string CamelCase(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);

    public static JsonNode SchemaOf(Type type) => JsonSchemaExporter.GetJsonSchemaAsNode(SchemaOptions, type, new JsonSchemaExporterOptions
    {
        TreatNullObliviousAsNonNullable = true,
        TransformSchemaNode = (ctx, node) => ctx.TypeInfo.Type == typeof(TranslatableText) ? TextSchema.DeepClone()
            : ctx.PropertyInfo?.CustomConverter is ValueAsText ? ValueSchema.DeepClone() : WithWords(ctx.PropertyInfo, node)
    });

    private static JsonNode WithWords(JsonPropertyInfo? property, JsonNode node)
    {
        if (property?.AttributeProvider?.GetCustomAttributes(typeof(KnownWordsAttribute), inherit: false) is not [KnownWordsAttribute known]) return node;
        var words = known.Words.Select(word => (JsonNode?)word);
        node["enum"] = new JsonArray((node["type"] is JsonArray ? words.Append(null) : words).ToArray());   // an option that may be left empty
        return node;
    }

    public static IReadOnlyList<PropertyInfo> ParametersOf(Type component) =>
        component.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<ParameterAttribute>() is not null).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();

    public static ComponentManifest Generate(string key, Type component)
    {
        var attr = component.GetCustomAttribute<PemsComponentAttribute>()
            ?? throw new InvalidOperationException($"{component.FullName} has no [PemsComponent] attribute, so it has no manifest.");
        if (!string.Equals(attr.Key, key, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{component.FullName} is registered as '{key}' but its attribute says '{attr.Key}'.");

        var all = ParametersOf(component);
        var parameters = all.Select(p => new ManifestParameter(CamelCase(p.Name), p.PropertyType.Name, KindOf(p.PropertyType),
            p.GetCustomAttribute<EditorRequiredAttribute>() is not null)).ToList();
        var data = all.Where(p => KindOf(p.PropertyType) == "option").ToList();

        // One required parameter named Options: the instance options JSON is that record itself (the common case: button, badge, states).
        var optionsParameter = data.Count == 1 && data[0].Name == "Options" ? "Options" : null;
        var schema = optionsParameter is null ? SchemaOf(data) : SchemaOf(data[0].PropertyType);
        if (schema["properties"] is JsonObject properties) AddSharedSettings(properties);
        var names = (schema["properties"] as JsonObject)?.Select(p => p.Key).ToList() ?? [];

        return new ComponentManifest
        {
            Key = attr.Key,
            Component = component.FullName ?? component.Name,
            Category = attr.Category,
            Icon = attr.Icon,
            NameKey = "component." + attr.Key,
            OptionsParameter = optionsParameter,
            Options = schema,
            Parameters = parameters,
            Sample = ComponentSamples.Get(attr.Key),
            Settings = names.Where(n => ComponentSettings.IsSetting(attr.Key, n)).ToList(),
            Inputs = names.Where(n => !ComponentSettings.IsSetting(attr.Key, n)).ToList()
        };
    }

    /// <summary>The schema of a component without one options record: an object with a property for each parameter.</summary>
    private static JsonObject SchemaOf(List<PropertyInfo> parameters)
    {
        var props = new JsonObject();
        var required = new JsonArray();
        foreach (var p in parameters)
        {
            props[CamelCase(p.Name)] = SchemaOf(p.PropertyType);
            if (p.GetCustomAttribute<EditorRequiredAttribute>() is not null) required.Add(CamelCase(p.Name));
        }
        var obj = new JsonObject { ["type"] = "object", ["properties"] = props, ["additionalProperties"] = false };
        if (required.Count > 0) obj["required"] = required;
        return obj;
    }

    /// <summary>
    /// Typed Baseline: every component shows the variant input, default "default"; one that does not declare it gets it engine-provided.
    /// The same for the other two shared settings, size (sm, md, lg) and css (extra classes after the component's own).
    /// </summary>
    private static void AddSharedSettings(JsonObject properties)
    {
        if (!properties.ContainsKey(ComponentLook.Variant))
            properties[ComponentLook.Variant] = new JsonObject
            {
                ["type"] = "string",
                ["pattern"] = ComponentLook.NamePatternText,
                ["default"] = ComponentLook.Default,
                [ComponentLook.EngineProvided] = true
            };
        if (!properties.ContainsKey(ComponentLook.Size))
            properties[ComponentLook.Size] = new JsonObject
            {
                ["enum"] = new JsonArray(ComponentSize.Sm, ComponentSize.Md, ComponentSize.Lg),
                ["default"] = ComponentSize.Md,
                [ComponentLook.EngineProvided] = true
            };
        if (!properties.ContainsKey(ComponentLook.Css))
            properties[ComponentLook.Css] = new JsonObject
            {
                ["type"] = "string",
                ["pattern"] = ComponentLook.CssPatternText,
                [ComponentLook.EngineProvided] = true
            };
    }

    private static string KindOf(Type t) =>
        t == typeof(RenderFragment) || (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(RenderFragment<>)) ? "slot" :
        t == typeof(EventCallback) || (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(EventCallback<>)) ? "event" : "option";
}
