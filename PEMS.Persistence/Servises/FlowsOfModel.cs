using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>A model with its workflows, as one thing that is worked on. A workflow of the model's key is its own, any other names its model
/// (<c>of</c>). Each is found by its reference (<see cref="ServedDefinitions"/>), whichever row holds it.</summary>
public static class FlowsOfModel
{
    /// <summary>The key of the model a workflow belongs to; <paramref name="flow"/> is its document, as it is served or as it is stored.</summary>
    public static string ModelKey(string key, JsonObject? flow)
        => Str(flow?["of"]) ?? Str((flow?[SlugKinds.Flow] as JsonObject)?["of"]) ?? key;

    /// <summary>The reference of the model a workflow belongs to; any other reference as it is.</summary>
    public static async Task<string> ModelOfAsync(IDefinitionService definitions, string reference, CancellationToken ct = default)
    {
        if (ServedDefinitions.Plain(reference).Split(':', 3) is not [var app, SlugKinds.Flow, var key]) return reference;
        var flow = await ServedDefinitions.FindAsync(definitions, reference, ct: ct) is { } served
            ? (await ServedDefinitions.CurrentAsync(definitions, served, ct))?.Root : null;
        return $"{app}:{SlugKinds.Model}:{ModelKey(key, flow)}";
    }

    /// <summary>The references of the workflows of the model at <paramref name="reference"/>, its own first; none for another kind.</summary>
    public static async Task<List<string>> OfAsync(IDefinitionService definitions, IDefinitionStore? store, string reference, CancellationToken ct = default)
    {
        if (ServedDefinitions.Plain(reference).Split(':', 3) is not [var app, SlugKinds.Model, var model]) return [];
        var own = $"{app}:{SlugKinds.Flow}:{model}";
        var flows = await ServedDefinitions.FindAsync(definitions, own, ct: ct) is null ? new List<string>() : [own];
        if (store is null) return flows;
        var others = (await store.ListPublishedAsync(SlugKinds.Flow, app, ct)).Where(f => f.Key != model
            && ModelKey(f.Key, ServedDefinitions.Parse(f.PayloadJson)) == model);
        flows.AddRange(others.Select(f => $"{app}:{SlugKinds.Flow}:{f.Key}").Order(StringComparer.Ordinal));
        return flows;
    }

    /// <summary>The definition at <paramref name="reference"/> and the workflows of a model, one for each stored row that holds some of them.</summary>
    public static async Task<List<(string Reference, ServedDefinition Served)>> RowsAsync(IDefinitionService definitions, IDefinitionStore? store,
        string reference, CancellationToken ct = default)
    {
        var rows = new List<(string Reference, ServedDefinition Served)>();
        foreach (var part in (await OfAsync(definitions, store, reference, ct)).Prepend(reference))
            if (await ServedDefinitions.FindAsync(definitions, part, ct: ct) is { } served && rows.All(r => r.Served.Row.Id != served.Row.Id))
                rows.Add((part, served));
        return rows;
    }
}
