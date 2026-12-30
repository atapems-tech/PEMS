using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>What the definitions of the other modules name of a module that is switched off (<see cref="ModuleSwitch"/>): a source gives no rows, a part, a
/// button and a link are not drawn. What does not exist in a live module stays an error.</summary>
public static class SwitchedOff
{
    /// <summary>Whether an address (<c>/d/key</c>, <c>/p/key</c>, a slug address) leads into a module that is switched off.</summary>
    public static bool IsOff(this IDefinitionStore store, string? address)
        => store.Switch is { Any: true } modules && address?.StartsWith('/') == true && modules.IsDisabledPath(address);

    public static bool IsOffModel(this IDefinitionStore store, string? model) => model is not null && store.IsOff("/" + model.Replace('.', '/'));

    /// <summary>Whether all the rows of a data source belong to a module that is switched off: by its key, by the model it reads, or by the source it starts
    /// from when it adds no other rows. <paramref name="parameters"/> are those of a source written in place, which has no key.</summary>
    public static async Task<bool> IsOffSourceAsync(this IDefinitionStore store, string? key, JsonObject? parameters, CancellationToken ct)
    {
        if (store.Switch is not { Any: true }) return false;
        for (var depth = 0; depth < RowsPipelineProvider.MaxDepth; depth++)
        {
            if (parameters is null && store.IsOff("/d/" + key)) return true;
            if (parameters is null && key is not null && await store.GetPublishedAsync("data-source", key, ct: ct) is { } source)
                parameters = JsonNode.Parse(source.PayloadJson)?["parameters"] as JsonObject;
            if (parameters is null) return false;
            if (store.IsOffModel(Str(parameters["model"]))) return true;
            if (Objects(parameters["stages"]).Any(s => s["union"] is not null)) return false;
            if (store.IsOffModel(Str((parameters[GridSource.ReadProperty] as JsonObject)?["model"]))) return true;
            (key, parameters) = (Str(parameters["source"]), null);
        }
        return false;
    }
}
