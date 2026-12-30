using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>The way between a model and the workflows it holds, by their references.</summary>
public static class FlowsOfModel
{
    /// <summary>The key of the model a workflow belongs to; <paramref name="flow"/> is its document, as it is served or as it is stored.</summary>
    public static string ModelKey(string key, JsonObject? flow)
        => Str(flow?["of"]) ?? Str((flow?[SlugKinds.Flow] as JsonObject)?["of"]) ?? key;

    /// <summary>The reference of the model a workflow belongs to; any other reference as it is.</summary>
    public static async Task<string> ModelOfAsync(IDefinitionService definitions, string reference, CancellationToken ct = default)
    {
        if (ServedDefinitions.Plain(reference).Split(':', 3) is not [var app, SlugKinds.Flow, var key]) return reference;
        var served = await ServedDefinitions.FindAsync(definitions, reference, ct: ct);
        if (served is { Row: { Kind: SlugKinds.Model } row }) return $"{row.AppKey}:{row.Kind}:{row.Key}";
        var flow = served is null ? null : (await ServedDefinitions.CurrentAsync(definitions, served, ct))?.Root;
        return $"{app}:{SlugKinds.Model}:{ModelKey(key, flow)}";
    }

    /// <summary>The references of the workflows the model at <paramref name="reference"/> holds, its own first; none for another kind.</summary>
    public static async Task<List<string>> OfAsync(IDefinitionService definitions, string reference, CancellationToken ct = default)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference, ct: ct) is not { Row: { Kind: SlugKinds.Model } row } served
            || ServedDefinitions.Parse((await ServedDefinitions.CurrentAsync(definitions, served, ct))?.RowPayload) is not { } model) return [];
        return NestedDefinitions.In(row.Kind, model).Select(held => held.Nest.Key).OrderBy(key => key != row.Key).ThenBy(key => key, StringComparer.Ordinal)
            .Select(key => $"{row.AppKey}:{SlugKinds.Flow}:{key}").ToList();
    }
}
