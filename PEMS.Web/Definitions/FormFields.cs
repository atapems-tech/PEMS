using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1268: fields of a form that are worked out when it opens, by the key a form names in <c>fieldsFrom.source</c>. The current value of a field is its <c>default</c>.</summary>
public interface IFormFieldsSource
{
    string Key { get; }

    /// <summary>The fields for the values of the address (<paramref name="request"/>); <paramref name="from"/> is the setting of the form.</summary>
    Task<IReadOnlyList<FieldDescriptor>> FieldsAsync(FormFieldsFrom from, PipelineRequest request, CancellationToken ct);
}

/// <summary>
/// SCRUM-1268: the hydrate stage of a form with <c>fieldsFrom</c>: the fields of the named source follow the fields the form has, before the options are read, so a worked out field takes its options,
/// its checks and its post as any other field. An unknown source gives no fields. The form's own permission was asked before.
/// </summary>
public sealed class FormFieldsHydrator(IEnumerable<IFormFieldsSource> sources) : IDefinitionHydrator
{
    public int Order => 50;

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind != "form" || definition.Payload["fields"] is not JsonArray fields || definition.Payload["fieldsFrom"]?.Deserialize<FormFieldsFrom>(PemsJson.Options) is not { } from) return;
        if (sources.FirstOrDefault(s => s.Key == from.Source) is not { } source) return;
        var found = await source.FieldsAsync(from, request, ct);
        foreach (var field in found) fields.Add(JsonSerializer.SerializeToNode(field, PemsJson.Options));
        definition.Counts["fields"] = found.Count;
    }
}
