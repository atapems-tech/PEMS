using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;

namespace PEMS.Web.Definitions;

/// <summary>The fields of the form that edits one part of a definition (address values <c>ref</c>, <c>pointer</c>, <c>add</c>).</summary>
public sealed class DefinitionPartFields(IServiceScopeFactory scopes, ComponentManifestCatalog? catalog = null) : IFormFieldsSource
{
    public string Key => "definition-part";

    public async Task<IReadOnlyList<FieldDescriptor>> FieldsAsync(FormFieldsFrom from, PipelineRequest request, CancellationToken ct)
    {
        var pointer = request.Parameters?.GetValueOrDefault("pointer") is { Length: > 0 } given ? given : "/";
        using var scope = scopes.CreateScope();
        var schema = await PartSchema.ReadAsync(scope.ServiceProvider, catalog, request.Parameters?.GetValueOrDefault("ref")
            ?? "", pointer, request.Culture, ct);
        if (schema is null) return [];
        // an engine text nobody changed yet opens with the words the program ships
        if (schema.Node is null && JsonPointer.Segments(pointer) is ["settings", ModuleSettings.Texts, var key] && DefaultTexts.Shipped(key) is { } shipped)
            schema = schema with { Node = DefaultTexts.Json(shipped) };
        var (shape, inputs) = Shape(schema, request.Parameters?.GetValueOrDefault("add") == "yes");
        var fields = new List<FieldDescriptor> { new() { Name = DefinitionParts.ShapeField, Label = TranslatableText.Literal("shape"), Hidden = true,
            Default = shape } };
        if (shape is DefinitionParts.Entry or DefinitionParts.ListEntry)
            fields.Add(new() { Name = DefinitionParts.NameField, Label = EntryName, Required = true, MaxLength = 200, Dir = "ltr",
                HelpText = schema.NameHelp is { } said ? TranslatableText.Literal(said) : EntryHelp,
                Options = await NamesAsync(scope.ServiceProvider, schema, request) });
        fields.AddRange(inputs.SelectMany(i => Fixed(Fields(i, from, shape == DefinitionParts.Entry && i.Property.Required), schema.Fixed.At(
            shape == DefinitionParts.Whole && i.Name.Length > 0 ? JsonPointer.Append(pointer, i.Name) : pointer))));
        return fields;
    }

    // the fields an entry can be named by, without the ones that are there; null when its name is free
    private static async Task<IReadOnlyList<FieldOption>?> NamesAsync(IServiceProvider services, PartSchema schema, PipelineRequest request)
    {
        if (schema.FieldsOf is not { } model || services.GetService<IDefinitionDesigner>() is not { } designer) return null;
        var reference = model.Length > 0 ? $"{request.AppKey}:{SlugKinds.Model}:{model}" : request.Parameters?.GetValueOrDefault("ref") ?? "";
        return (await designer.SlugOptionsAsync(reference, "fields", request.Culture)).Where(o => (schema.Node as JsonObject)?.ContainsKey(o.Value) != true)
            .Select(o => new FieldOption { Value = o.Value, Label = TranslatableText.Literal(o.Label) }).ToList();
    }

    /// <summary>The part the form edits, by its name.</summary>
    public TranslatableText? Title(PipelineRequest request)
    {
        var names = JsonPointer.Segments(request.Parameters?.GetValueOrDefault("pointer")).Where(n => n != "payload" && !n.All(char.IsAsciiDigit)).ToList();
        return names.Count == 0 ? null : request.Parameters?.GetValueOrDefault("add") == "yes" ? EngineText("part.newIn", InputName(names[^1])) : InputName(names[^1]);
    }

    // what has a value or is required stands open; with less than this, the first inputs of the catalog too, as they are the main ones
    private const int Open = 8;

    /// <summary>The inputs that say nothing yet, for the fold at the end of the form: a new part opens with its main inputs, an old one with what it
    /// says.</summary>
    public IReadOnlyList<string> Seldom(IReadOnlyList<FieldDescriptor> fields)
    {
        var inputs = fields.Where(f => !f.Hidden).GroupBy(f => DefinitionParts.PropertyOf(f.Name) ?? f.Name, StringComparer.Ordinal).ToList();
        var empty = inputs.Where(i => i.All(f => string.IsNullOrEmpty(f.Default) && !f.Required)).ToList();
        return empty.Skip(Math.Max(0, Open - (inputs.Count - empty.Count))).SelectMany(i => i.Select(f => f.Name)).ToList();
    }

    private static IEnumerable<FieldDescriptor> Fixed(IEnumerable<FieldDescriptor> fields, ReadOnlyPart? part)
        => part is null ? fields : fields.Select(f => f with { ReadOnly = true, HelpText = Msg(part.Reason(persian: false), part.Reason(persian: true)) });

    /// <summary>What the form writes at the pointer, and its inputs: the object there, the list of plain texts there, or a new item or entry (of the type of
    /// the ones beside it).</summary>
    public static (string Shape, IReadOnlyList<PartInput> Inputs) Shape(PartSchema schema, bool add)
    {
        if (schema.Type == DefinitionValueTypes.List)
        {
            if (!add && schema.IsLines)
                return (DefinitionParts.Values, [Own(DefinitionParts.Lines, schema)]);
            return (DefinitionParts.Item, schema.Properties.Count > 0 ? DefinitionParts.Inputs(null, schema.Properties)
                : [Own(DefinitionValueTypes.Text, schema)]);
        }
        // a list of parts gets them one by one, after its name
        if (add && schema is { Keyed: true, EntryType: DefinitionValueTypes.List })
            return (DefinitionParts.ListEntry, schema.Entries.Count > 0 ? [] : [Own(DefinitionParts.Lines, schema)]);
        if (add && schema.Keyed)
            return (DefinitionParts.Entry, schema.EntryType == DefinitionValueTypes.Object ? DefinitionParts.Inputs(null, schema.Entries)
                : [Own(schema.EntryType, schema)]);
        var part = schema.Node as JsonObject
            ?? (schema.Short is { } name && schema.Node is JsonValue plain ? new JsonObject { [name] = plain.DeepClone() } : null);
        return (DefinitionParts.Whole, DefinitionParts.Inputs(part, schema.Properties));
    }

    // the value itself, under no property name
    private static PartInput Own(string type, PartSchema schema)
        => new("", type, new SchemaProperty("", type, false, 0, 0, [], schema.Description, "value"), type == DefinitionParts.Lines ? schema.Node as JsonArray : null);

    private static IEnumerable<FieldDescriptor> Fields(PartInput input, FormFieldsFrom from, bool required)
    {
        var source = input.Property.Of is { } of ? from.Names?.GetValueOrDefault(of) : null;
        if (input.Type == DefinitionParts.Names && source is null) input = input with { Type = DefinitionParts.Lines };   // the form does not know them
        var help = Help(input);
        foreach (var ((name, text), i) in DefinitionParts.Shown(input.Type, input.Name, input.Value).Select((s, i) => (s, i)))
        {
            var label = input.Name.Length == 0 ? OwnValue : input.Type == DefinitionValueTypes.Texts
                ? EngineText(i == 0 ? "part.inEnglish" : "part.inPersian", InputName(input.Name))
                : InputName(input.Name);
            var field = new FieldDescriptor { Name = name, Label = label, HelpText = i == 0 ? help
                : null, Required = required, Default = text, Kind = KindOf(input, text), Dir = DirOf(input.Type, i) };
            yield return input.Type switch
            {
                DefinitionValueTypes.YesNo => field with { Options = YesNo },
                DefinitionValueTypes.Number => field with { Step = "any" },
                DefinitionParts.Lines => field with { Rows = 4, Span = 2 },
                DefinitionParts.Names => field with { Ordered = true, Span = 2, OptionsFrom = source, OptionsArgs = from.NameArgs },
                DefinitionValueTypes.Text when input.Property.Choices.Count > 0 => field with { Options = Choices(input, text) },
                DefinitionValueTypes.Text when source is not null => field with { OptionsFrom = source, OptionsArgs = from.NameArgs },
                _ => field.Kind == FieldKind.TextArea ? field with { Rows = 3, Span = 2 } : field,
            };
        }
    }

    // a text longer than this gets a text area
    private const int LongText = 80;

    private static FieldKind KindOf(PartInput input, string text) => input.Type switch
    {
        DefinitionValueTypes.YesNo => FieldKind.Select,
        DefinitionValueTypes.Number => FieldKind.Number,
        DefinitionParts.Lines => FieldKind.TextArea,
        DefinitionParts.Names => FieldKind.MultiSelect,
        DefinitionValueTypes.Text when input.Property.Choices.Count > 0 => FieldKind.Select,
        _ => text.Length > LongText || text.Contains('\n') ? FieldKind.TextArea : FieldKind.Text,
    };

    // a text in two languages follows its language, any other its first letter (names and expressions are left to right)
    private static string? DirOf(string type, int language) => type == DefinitionValueTypes.Texts ? (language == 0 ? "ltr" : "rtl")
        : type is DefinitionValueTypes.Text or DefinitionParts.Lines ? "auto" : null;

    private static TranslatableText? Help(PartInput input)
    {
        var parts = new List<string>();
        if (input.Property.Description is { Length: > 0 } described) parts.Add(described);
        if (input.Type == DefinitionParts.Lines)
            return parts.Count == 0 ? EngineText("part.onePerLine") : EngineText("part.describedOnePerLine", parts[0]);
        if (parts.Count == 0 && input.Property.Examples.Count > 0)
            return EngineText("definition.example", string.Join(" | ", input.Property.Examples));
        return parts.Count == 0 ? null : TranslatableText.Literal(parts[0]);
    }

    // a value the list does not know stays a choice, so an old value is never lost
    private static List<FieldOption> Choices(PartInput input, string value)
    {
        var choices = input.Property.Choices;
        return choices.Concat(value.Length > 0 && !choices.Contains(value) ? new[] { value } : [])
            .Select(c => new FieldOption { Value = c, Label = input.Property.ChoicesIn is { } group ? DefinitionCatalog.WordsOf(group, c)
                : ChoiceName(input.Name, c) }).ToList();
    }

    private static IReadOnlyList<FieldOption> YesNo =>
    [
        new() { Value = "true", Label = EngineText("engine.yes") },
        new() { Value = "false", Label = EngineText("engine.no") },
    ];

    private static TranslatableText EntryName => EngineText("definition.nameNewPart");
    private static TranslatableText EntryHelp => EngineText("definition.nameKnownByHereExample");
    private static TranslatableText OwnValue => EngineText("definition.value");
}
