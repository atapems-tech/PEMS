using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The hydrate stage of a page or a form that names the choices of a field: <c>"labels": "shop.order.kind"</c> of a column, <c>"options": { "of":
/// "shop.order.state", "only": ["draft"] }</c> of a filter or a form field (<see cref="ParameterSettings"/>).</summary>
public sealed class ChoicesHydrator(ParameterSettings settings) : IDefinitionHydrator
{
    public int Order => 50;   // before the options and the defaults of a form

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind is not ("page" or "form") || definition.Payload is not JsonObject payload) return;
        if (await settings.WithTextsAsync(payload, ct, request.Roles) is not JsonObject whole || ReferenceEquals(whole, payload)) return;
        foreach (var name in payload.Select(p => p.Key).ToList())
        {
            var value = whole[name];
            whole.Remove(name);
            payload[name] = value;
        }
    }
}
