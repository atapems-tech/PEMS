using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-437 (#437): the two handlers that make "a list and a button on a page from stored definitions only" real: grid rows of the Departments (the first grid data source) and a button that runs a workflow
// action. Both are registered code that a definition names; neither is reachable without the rights of the user.

/// <summary>
/// <c>workflow.execute</c>: a button runs one action of a workflow instance (approve, reject, return ...). The action definition lists in <c>parameters.objectTypes</c> the business object types it may act on
/// (a module that keeps its own status in step with the workflow keeps its own service and is simply not listed); the handler then checks that the engine offers this action to this user and that a reason is
/// given where the shared rule asks for one, and runs it through the runtime, which applies the permission, segregation of duties and conditions again.
/// Values: <c>instanceId</c>, <c>actionType</c>, <c>comment</c>.
/// SCRUM-1250 (ERP round 1): as a step after a write of the record the instance belongs to, the instance is named by its record: parameter <c>objectType</c> (the name the runtime keeps the record
/// under, one of <c>objectTypes</c>) with the value <c>recordId</c> in place of <c>instanceId</c>; with <c>"idle": "skip"</c> a record without a running instance is left as it is (the step is done,
/// nothing runs) in place of a refusal. <c>"unavailable": "skip"</c> does the same when the workflow does not offer the action to this user: the write before it stands, and the message says that the task
/// stays open.
/// SCRUM-1350: with <c>objectType</c>, a record without a running instance under that name is looked up under the other names of <c>objectTypes</c> (instances kept under an older name).
/// <c>"actAs": "Unit:{discipline}"</c>: a participant name the start gave the stage (<c>workflow.start</c>, participants) that stands for a fact of the actor: {employee} or {discipline} of the
/// signed-in user, never a posted value. <c>Comment</c> (an approval with a note) may be given wherever Approve is offered.
/// </summary>
public sealed class WorkflowExecuteAction(IServiceScopeFactory scopes) : IActionHandler
{
    /// <summary>SCRUM-1350: the parameter that names the participant the actor stands for.</summary>
    public const string ActAs = "actAs";

    /// <summary>The participant name of an <see cref="ActAs"/> template for this user; null when the user lacks a fact it names. Pure.</summary>
    public static string? Participant(string template, FlowUser user)
    {
        if (template.Contains("{employee}", StringComparison.Ordinal) && user.Employee is null || template.Contains("{discipline}", StringComparison.Ordinal) && user.Discipline is null) return null;
        return template.Replace("{employee}", user.Employee?.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{discipline}", user.Discipline?.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>The offered action a decision is taken as: the action itself, and for Comment (an approval with a note) also Approve. Pure.</summary>
    public static WorkflowAvailableAction? Offered(IReadOnlyList<WorkflowAvailableAction> actions, string actionType)
        => actions.FirstOrDefault(a => a.ActionType == actionType) ?? (actionType == "Comment" ? actions.FirstOrDefault(a => a.ActionType == "Approve") : null);

    public string Key => "workflow.execute";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (parameters?["objectTypes"] is not JsonArray types || types.Count == 0 || types.Any(t => t is not JsonValue v || !v.TryGetValue<string>(out var s) || string.IsNullOrWhiteSpace(s)))
            return [new("/objectTypes", "required", "Def_Err_Required", "workflow.execute needs parameters.objectTypes: the business object types it may act on (a non-empty list of names).")];
        var errors = new List<DefinitionFieldError>();
        if (parameters["objectType"] is { } named && !types.Any(t => (string?)t == EntityJson.Str(named)))
            errors.Add(new("/objectType", "wrong-type", "Def_Err_Type", "objectType is one of objectTypes: the name the runtime keeps the record of the value recordId under."));
        if (parameters["idle"] is { } idle && EntityJson.Str(idle) != "skip") errors.Add(new("/idle", "wrong-type", "Def_Err_Type", "idle is \"skip\": a record without a running instance is left as it is."));
        if (parameters["unavailable"] is { } unavailable && EntityJson.Str(unavailable) != "skip") errors.Add(new("/unavailable", "wrong-type", "Def_Err_Type", "unavailable is \"skip\": an action the workflow does not offer to this user is left out."));
        if (parameters[ActAs] is { } actAs && (EntityJson.Str(actAs) is not { Length: > 0 and <= 100 } template || !template.Contains("{employee}", StringComparison.Ordinal) && !template.Contains("{discipline}", StringComparison.Ordinal)))
            errors.Add(new("/" + ActAs, "wrong-type", "Def_Err_Type", "actAs is a participant name with {employee} or {discipline} of the signed-in user."));
        return errors;
    }

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var byRecord = EntityJson.Str(invocation.Parameters?["objectType"]);
        var skipIdle = EntityJson.Str(invocation.Parameters?["idle"]) == "skip";
        var instanceId = 0;
        if (byRecord is null && !int.TryParse(invocation.Values.GetValueOrDefault("instanceId"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out instanceId))
            return ActionOutcome.Refused(Msg("The workflow instance is missing.", "نمونه‌ی گردش‌کار مشخص نیست."));
        var recordId = 0;
        if (byRecord is not null && !int.TryParse(invocation.Values.GetValueOrDefault("recordId"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out recordId))
            return ActionOutcome.Refused(Msg("The record of the workflow is missing.", "رکورد گردش‌کار مشخص نیست."));
        var actionType = invocation.Values.GetValueOrDefault("actionType")?.Trim();
        if (string.IsNullOrEmpty(actionType)) return ActionOutcome.Refused(Msg("The action is missing.", "اقدام مشخص نیست."));
        var comment = WorkflowActionRules.Normalize(invocation.Values.GetValueOrDefault("comment"));
        var reasonError = WorkflowActionRules.ValidateAction(actionType, comment);
        if (reasonError is not null) return ActionOutcome.Refused("comment", TranslatableText.Literal(reasonError));

        using var scope = ActionScope.Open(scopes);
        var runtime = scope.ServiceProvider.GetRequiredService<IWorkflowRuntime>();
        var readModel = scope.ServiceProvider.GetRequiredService<IWorkflowReadModelService>();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();

        var instance = byRecord is null ? await runtime.GetInstanceByIdAsync(instanceId) : await runtime.GetInstanceAsync(byRecord, recordId);
        if (byRecord is not null && instance is not { Status: "Running" })
            foreach (var older in (invocation.Parameters!["objectTypes"] as JsonArray ?? []).Select(t => (string?)t).OfType<string>().Where(t => t != byRecord))
                if (await runtime.GetInstanceAsync(older, recordId) is { Status: "Running" } running) { instance = running; break; }
        if (skipIdle && instance is not { Status: "Running" }) return ActionOutcome.Done();
        if (instance is not null) instanceId = instance.WorkflowInstanceId;
        var allowedTypes = (invocation.Parameters?["objectTypes"] as JsonArray)?.Select(t => (string?)t).ToHashSet(StringComparer.Ordinal) ?? [];
        if (instance is null || !allowedTypes.Contains(instance.BusinessObjectType)) return ActionOutcome.Refused(Msg("This workflow cannot be acted on from here.", "این گردش‌کار از اینجا قابل اقدام نیست."));
        if (instance.Status != "Running") return ActionOutcome.Refused(Msg($"The workflow is {instance.Status}.", $"گردش‌کار در وضعیت «{instance.Status}» است."));

        var employeeId = invocation.UserName is null ? null : await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        var roles = invocation.Roles.ToList();
        if (EntityJson.Str(invocation.Parameters?[ActAs]) is { } template && Participant(template, await FlowUser.OfAsync(db, invocation.UserName, invocation.Roles, ct, employeeId)) is { } participant) roles.Add(participant);
        var actions = await readModel.GetAvailableActionsAsync(instanceId, new WorkflowUserContext(employeeId, roles), ct);
        var action = Offered(actions, actionType);
        if (action is not { IsAllowed: true } && EntityJson.Str(invocation.Parameters?["unavailable"]) == "skip")
            return ActionOutcome.Done(Msg("Saved. The workflow task stays open: its action is not available to you.", "ثبت شد. کار گردش‌کار باز می‌ماند: اقدام آن در دسترس شما نیست."));
        if (action is null) return ActionOutcome.Refused(Msg($"The action \"{actionType}\" is not available to you at the current stage.", $"اقدام «{actionType}» در مرحله‌ی جاری برای شما در دسترس نیست."));
        if (!action.IsAllowed) return ActionOutcome.Refused(Msg($"The action \"{actionType}\" is not allowed ({action.DeniedReason}).", $"اقدام «{actionType}» مجاز نیست ({action.DeniedReason})."));

        // SCRUM-1118: the value participants names the roles of the next stage, for a flow that leaves them to the run (as participants of workflow.start does for the first stage)
        var next = WorkflowStartAction.ParticipantsOf(invocation.Values.GetValueOrDefault(WorkflowStartAction.Participants));
        try { await runtime.ExecuteActionAsync(instanceId, actionType, employeeId, roles, comment, invocation.IpAddress, invocation.UserAgent, next); }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            return ActionOutcome.Refused(TranslatableText.Literal(ex.Message));
        }
        catch (DbUpdateConcurrencyException)
        {
            return ActionOutcome.Refused(Msg("Someone else changed this record at the same time; reload and try again.", "رکورد هم‌زمان توسط کاربر دیگری تغییر کرد؛ دوباره بارگذاری کنید."));
        }
        return ActionOutcome.Done();
    }
}
