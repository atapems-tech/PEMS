using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): workflow.cancel (a step): ends the running workflow instance of a record without a decision of its stage, when the record leaves the step another way (its
// owner takes it back, its route is worked out again).
//   { "handler": "workflow.cancel", "parameters": { "recordType": "shop.order", "objectType": "Order" }, "values": { "recordId": "field:id", "reason": "literal:Routed again" } }
// recordType is the record the instance belongs to; objectType is the name the runtime keeps it under (the record type key when left out, as workflow.start). The user needs the edit
// right of the record type and must see the row. A record without a running instance is left as it is (the step is done). The runtime writes its own history row with the user's
// employee and the reason. It returns cancelled (true | false).

public sealed class WorkflowCancelAction(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "workflow.cancel";
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["cancelled"];
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        foreach (var p in parameters ?? [])
            if (!CatalogInputs.Of("action:workflow.cancel").Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of workflow.cancel."));
        if (parameters?[WorkflowStartAction.ObjectType] is { } objectType && !WorkflowStartAction.IsObjectType(EntityJson.Str(objectType)))
            errors.Add(new("/" + WorkflowStartAction.ObjectType, "wrong-type", "Def_Err_Type", "objectType is the name the runtime keeps the record under: letters, digits, . and -, a letter first, at most 100."));
        return errors;
    }

    /// <summary>SCRUM-1364: the rights part of the run (the edit right of the record type), no row read; the run and <see cref="MayAsync"/> ask this one check.</summary>
    private static async Task<(RecordType? Type, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct) is not { } type)
            return (null, GateResult.Stop(ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."))));
        return await RecordAccess.CanWriteAsync(services, type, type.EditPermission, invocation.Roles, ct) ? (type, GateResult.Pass)
            : (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (!int.TryParse(invocation.Values.GetValueOrDefault("recordId") ?? invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var recordId))
            return ActionOutcome.Refused(Msg("The record is missing.", "رکورد مشخص نیست."));
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, gate) = await GateAsync(services, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var type = gated!;
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!await RecordRowAccess.CanSeeAsync(db, await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct), recordId, invocation.Roles, invocation.UserName, ct))
            return ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        var instance = await services.GetRequiredService<IWorkflowRuntime>().GetInstanceAsync(WorkflowStartAction.ObjectTypeOf(invocation.Parameters, type.Key), recordId);
        var cancelled = false;
        if (instance is { Status: "Running" })
        {
            var employeeId = invocation.UserName is null ? null : await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
            cancelled = await services.GetRequiredService<IWorkflowInstanceControl>().CancelInstanceAsync(instance.WorkflowInstanceId, employeeId, invocation.Values.GetValueOrDefault("reason"), ct);
        }
        return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["cancelled"] = cancelled ? "true" : "false" });
    }
}
