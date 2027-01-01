using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>An action that writes to a model everyone may write to names its right, or says that it is open (<c>"open": true</c>); so no action is open by
/// oversight. An action of steps is asked as a whole: one step that asks a right, or takes a step of a flow, speaks for all of them
/// when it always runs (no <c>when</c>). A model with <c>rowAccess</c> is not asked: its rows say whose they are.</summary>
public sealed class OpenWriteCheck(IDefinitionStore store) : IDefinitionKeyedCheck
{
    public const string Property = "open";
    private static readonly string[] Rights = ["permission", "roles", "gate"];
    private static readonly IReadOnlyDictionary<string, string> Verbs = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["record.create"] = ModelOpenAccess.Create, ["record.createMany"] = ModelOpenAccess.Create, ["record.createFrom"] = ModelOpenAccess.Create,
        ["record.update"] = ModelOpenAccess.Edit, ["record.save"] = ModelOpenAccess.Edit,
        ["record.toggle"] = ModelOpenAccess.Edit, ["record.attach"] = ModelOpenAccess.Edit, ["record.delete"] = ModelOpenAccess.Delete,
    };

    public string Kind => "action";

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject action) return [];
        foreach (var write in Writes(action))
            if (Unsaid(write) is { } verb && Str(write["parameters"]?["model"]) is { } model
                && await store.GetPublishedAsync(SlugKinds.Model, model, appKey, ct) is { } published
                && JsonNode.Parse(published.PayloadJson) is JsonObject root && root[FixedModels.Property] is null
                && root["rowAccess"] is null && ModelOpenAccess.Of(root).Contains(verb))
                return [DefinitionFieldError.Told("/permission", "no-right", "Def_Err_Required", InBoth("model.actionNamesNoRight"))];
        return [];
    }

    /// <summary>The writes of an action that nobody speaks for: the action itself, or the steps of one that says nothing about who may.</summary>
    public static IEnumerable<JsonObject> Writes(JsonObject action)
    {
        if (Str(action["handler"]) != StepsAction.HandlerKey) return [action];
        var steps = (action["parameters"]?["steps"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        return Says(action) || steps.Any(s => s["when"] is null && (Says(s) || Speaks(Str(s["handler"]) ?? ""))) ? [] : steps;
    }

    /// <summary>The verb of an action that writes without a word about who may; null for any other action.</summary>
    public static string? Unsaid(JsonObject action) => Verbs.TryGetValue(Str(action["handler"]) ?? "", out var verb) && !Says(action) ? verb : null;

    private static bool Says(JsonObject action) => On(action[Property]) || Rights.Any(r => action[r] is not null || action["parameters"]?[r] is not null);

    // the step of a flow asks who may take it, and a check of a duty asks its right
    private static bool Speaks(string handler) => handler.StartsWith("workflow.", StringComparison.Ordinal) || handler == AccessCheckAction.HandlerKey;
}
