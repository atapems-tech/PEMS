using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>Fields of a form that are worked out when it opens, by the key a form names in <c>fieldsFrom.source</c>.</summary>
public interface IFormFieldsSource
{
    string Key { get; }

    Task<IReadOnlyList<FieldDescriptor>> FieldsAsync(FormFieldsFrom from, PipelineRequest request, CancellationToken ct);

    /// <summary>What the form is called for this request; null keeps its own title.</summary>
    TranslatableText? Title(PipelineRequest request) => null;

    /// <summary>The names of the fields that stand folded under <see cref="FormFieldsFrom.Rest"/>.</summary>
    IReadOnlyList<string> Seldom(IReadOnlyList<FieldDescriptor> fields) => [];
}

/// <summary>The hydrate stage of a form with <c>fieldsFrom</c>: the fields of the named source follow the fields the form has, before the options are read, so
/// a worked out field takes its options, its checks and its post as any other field.</summary>
public sealed class FormFieldsHydrator(IEnumerable<IFormFieldsSource> sources) : IDefinitionHydrator
{
    public int Order => 50;

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind != "form" || definition.Payload["fields"] is not JsonArray fields
            || definition.Payload["fieldsFrom"]?.Deserialize<FormFieldsFrom>(PemsJson.Options) is not { } from) return;
        if (sources.FirstOrDefault(s => s.Key == from.Source) is not { } source) return;
        var found = await source.FieldsAsync(from, request, ct);
        foreach (var field in found) fields.Add(JsonSerializer.SerializeToNode(field, PemsJson.Options));
        definition.Counts["fields"] = found.Count;
        if (source.Title(request) is { } called) definition.Payload["title"] = JsonSerializer.SerializeToNode(called, PemsJson.Options);
        if (from.Rest is not { } title || source.Seldom(found) is not { Count: > 0 } folded) return;
        if (definition.Payload["sections"] is not JsonArray sections) definition.Payload["sections"] = sections = [];
        sections.Add(JsonSerializer.SerializeToNode(new FormSectionDefinition
        {
            Key = "rest", Title = title, Fields = folded, Presentation = FormSectionPresentation.Disclosure,
        }, PemsJson.Options));
    }
}

/// <summary>The hydrate stage of a form with a field an active numbering scheme fills on save (<c>numberedBy</c>): it shows the next number and asks for
/// none.</summary>
public sealed class NumberedFieldsHydrator(INumberingService numbers) : IDefinitionHydrator
{
    public int Order => 56;

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind != "form" || definition.Payload["fields"] is not JsonArray fields) return;
        foreach (var field in fields.OfType<JsonObject>())
        {
            if (Str(field["numberedBy"]) is not { } type || await numbers.NextNumberAsync(type) is not { } next) continue;
            field["required"] = false;
            field["readOnly"] = !next.MayType;
            field["placeholder"] = next.Text;
            field["helpText"] = JsonSerializer.SerializeToNode(DefaultTexts.Text(next.MayType ? "form.numberTyped" : "form.numberGiven"), PemsJson.Options);
        }
    }
}
