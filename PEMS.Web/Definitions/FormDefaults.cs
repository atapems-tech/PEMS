using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the hydrate stage of a form whose field starts with a setting: <c>"default": "settings['shop.settings']['answer-days']"</c>. The value of the setting
/// (<see cref="ParameterSettings"/>) takes its place in this request's copy of the form; a setting without a value leaves the field empty.
/// </summary>
public sealed class FormDefaultsHydrator(ParameterSettings settings) : IDefinitionHydrator
{
    private const string Default = "default";

    public int Order => 55;   // after the worked out fields, before the options

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind != "form" || definition.Payload["fields"] is not JsonArray fields) return;
        foreach (var field in fields.OfType<JsonObject>().Where(f => ParameterSettings.IsSetting(Str(f[Default]))))
        {
            var filled = await settings.WithSettingsAsync(new JsonObject { [Default] = Str(field[Default]) }, ct);
            field[Default] = Str(filled?[Default]) is { } value and not "null" ? value : null;
        }
    }
}
