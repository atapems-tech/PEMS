using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>An action that writes to a model everyone may write to names its right, or says that it is open (<c>"open": true</c>); so no action is open by
/// oversight. A step of a longer action is not asked: its action is. Nor is a model with <c>rowAccess</c>: its rows say whose they are.</summary>
public sealed class OpenWriteCheck(IDefinitionStore store) : IDefinitionKeyedCheck
{
    public const string Property = "open";
    private static readonly string[] Rights = ["permission", "roles", "gate"];
    private static readonly IReadOnlyDictionary<string, string> Verbs = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["record.create"] = ModelOpenAccess.Create, ["record.update"] = ModelOpenAccess.Edit, ["record.save"] = ModelOpenAccess.Edit,
        ["record.toggle"] = ModelOpenAccess.Edit, ["record.attach"] = ModelOpenAccess.Edit, ["record.delete"] = ModelOpenAccess.Delete,
    };

    public string Kind => "action";

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
        => JsonNode.Parse(payloadJson) is JsonObject action && Unsaid(action) is { } verb && Str(action["parameters"]?["model"]) is { } model
            && await store.GetPublishedAsync(SlugKinds.Model, model, appKey, ct) is { } published
            && JsonNode.Parse(published.PayloadJson) is JsonObject root && root[FixedModels.Property] is null
            && root["rowAccess"] is null && ModelOpenAccess.Of(root).Contains(verb)
            ? [DefinitionFieldError.Told("/permission", "no-right", "Def_Err_Required", InBoth("model.actionNamesNoRight"))] : [];

    /// <summary>The verb of an action that writes without a word about who may; null for any other action.</summary>
    public static string? Unsaid(JsonObject action)
        => Verbs.TryGetValue(Str(action["handler"]) ?? "", out var verb) && !On(action[Property])
            && Rights.All(r => action[r] is null && action["parameters"]?[r] is null) ? verb : null;
}
