using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (SCRUM-1292 parity): a model the engine keeps ("system": true), such as the flow runtime's history, tasks, candidates and votes. Users only read it: it derives no save or delete
// action and no create or edit form, its list and detail are read-only, and a record action that names it is refused. The engine itself (RecordWrites, the flow runtime) still writes it.
public static class ModelSystemTables
{
    public const string Property = "system";

    private static readonly TranslatableText Refusal = TranslatableText.Of(("en", "These records are kept by the system; they can only be read."), ("fa", "این رکوردها را سامانه نگه می‌دارد و فقط خواندنی هستند."));

    /// <summary>Whether a model payload is kept by the engine.</summary>
    public static bool IsSystem(JsonObject? root) => root?[Property] is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    /// <summary>The definition check: <c>system</c> is true or false, and a system model has no split rights (it has no user writes).</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        if (node is not JsonValue v || !v.TryGetValue<bool>(out var on))
            errors.Add(new("/" + Property, "wrong-type", "Def_Err_Type", "system is true or false. | system مقدار true یا false است."));
        else if (on && (root[ModelRights.Property] is not null || ModelSingletons.IsSingleton(root)))
            errors.Add(new("/" + Property, "overlap", "Def_Err_Overlap", "A system model has no user writes: no rights and no singleton. | مدل سامانه‌ای نوشتن کاربر ندارد: نه rights و نه singleton."));
    }

    /// <summary>The refusal of a record action (create, update, delete, toggle) on a system model; null for any other.</summary>
    public static ActionOutcome? Refuse(RecordType type) => type.System ? ActionOutcome.Refused(Refusal) : null;
}
