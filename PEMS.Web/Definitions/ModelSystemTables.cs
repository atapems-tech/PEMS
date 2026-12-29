using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// A model the engine keeps ("system": true), such as the flow runtime's history, tasks, candidates and votes.
public static class ModelSystemTables
{
    public const string Property = "system";

    private static TranslatableText Refusal => EngineText("model.theseRecordsKeptBySystem");

    /// <summary>Whether a model payload is kept by the engine.</summary>
    public static bool IsSystem(JsonObject? root) => On(root?[Property]);

    /// <summary>The definition check: <c>system</c> is true or false, and a system model has no split rights (it has no user writes).</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        var on = errors.ExpectFlag(root[Property], "/" + Property, EngineBoth("model.systemTrueOrFalse"));
        if (on && (root[ModelRights.Property] is not null || ModelSingletons.IsSingleton(root)))
            errors.Overlap("/" + Property, EngineBoth("model.systemModelNoUserWrites"));
    }

    /// <summary>The refusal of a record action (create, update, delete, toggle) on a system model; null for any other.</summary>
    public static ActionOutcome? Refuse(RecordModel type) => type.System ? ActionOutcome.Refused(Refusal) : null;
}
