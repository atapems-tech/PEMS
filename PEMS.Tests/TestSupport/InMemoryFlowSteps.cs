using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1399: workflow.start, workflow.cancel and workflow.transition of a flow beside a record (<c>flow</c>) in place of the SQL of the engine: the place, the voters and the history are in the
/// <see cref="InMemoryFlowBook"/> of the database (<see cref="InMemoryFlowBook.For"/>); the step, the vote a user holds and the outcome of the votes are the engine's own code.
/// </summary>
public sealed partial class InMemoryRecordSteps
{
    private static (ModelFlow Flow, int Record, InMemoryFlowBook Book) Beside(PEMSDbContext db, JsonObject p, ActionInvocation invocation)
        => (Flow((string)p[FlowStep.Flow]!), int.Parse((invocation.Values.GetValueOrDefault("recordId") ?? invocation.Values["id"])!, CultureInfo.InvariantCulture), InMemoryFlowBook.For(db));

    private static Task<int?> EmployeeAsync(PEMSDbContext db, ActionInvocation invocation)
        => db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync();

    private static async Task<ActionOutcome> StartAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation)
    {
        var (flow, record, book) = Beside(db, p, invocation);
        if (!flow.Idle(book.Status(flow.ModelKey, record))) return ActionOutcome.Refused(TranslatableText.Literal("The workflow of this record is already running."));
        var first = flow.Initial!;
        if (Voters(first, invocation) is not { } voters) return ActionOutcome.Refused(ModelFlowActors.NoOneCanTakeThisStep(ModelFlowActors.NoParticipants));
        book.Start(flow.ModelKey, record, first.Slug, await EmployeeAsync(db, invocation));
        book.Ask(flow.ModelKey, record, voters);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["instanceId"] = record.ToString(CultureInfo.InvariantCulture) });
    }

    /// <summary>The roles that vote in a status: none in one without a vote, null when a vote has nobody.</summary>
    private static IReadOnlyList<string>? Voters(FlowStatus status, ActionInvocation invocation)
        => status.Vote is not { } vote ? [] : vote.Given ? WorkflowStartAction.ParticipantsOf(invocation.Values.GetValueOrDefault(WorkflowStartAction.Participants)) : vote.Roles is { Count: > 0 } roles ? roles : null;

    /// <summary>A record whose flow does not run is left as it is.</summary>
    private static async Task<ActionOutcome> CancelAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation)
    {
        var (flow, record, book) = Beside(db, p, invocation);
        var current = book.Status(flow.ModelKey, record);
        var idle = flow.Idle(current);
        if (!idle)
        {
            var step = flow.Leaving(current, (string)p[WorkflowCancelAction.Transition]!)!;
            book.Take(flow.ModelKey, record, step.Slug, current, step.To, await EmployeeAsync(db, invocation), invocation.Values.GetValueOrDefault("reason"));
        }
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["cancelled"] = idle ? "false" : "true" });
    }

    private static async Task<ActionOutcome> MoveBesideAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var (flow, record, book) = Beside(db, p, invocation);
        var current = book.Status(flow.ModelKey, record);
        if ((string?)p["idle"] == "skip" && flow.Idle(current)) return ActionOutcome.Done();
        var employee = await EmployeeAsync(db, invocation);
        var roles = invocation.Roles.ToList();
        if ((string?)p[WorkflowTransitionAction.ActAs] is { } template
            && WorkflowTransitionAction.Participant(template, await FlowUser.OfAsync(db, invocation.UserName, invocation.Roles, ct, employee)) is { } participant) roles.Add(participant);
        var votes = book.Votes(flow.ModelKey, record);
        var mine = ModelFlowActors.Slot(votes, invocation.UserName, ModelFlowActors.VoteRoles(roles, invocation.Values.GetValueOrDefault(ModelFlowActors.VoteAs)), employee, flow.Status(current)?.Vote?.PerRole ?? false);
        var asked = invocation.Values.GetValueOrDefault("transition") ?? invocation.Values.GetValueOrDefault("actionType");
        var step = (asked ?? "").Split(',').Select(name => flow.Named(current, name.Trim())).OfType<FlowTransition>()
            .FirstOrDefault(t => (t.ByVote ? mine is not null : t.Roles.Count == 0 || t.Roles.Any(roles.Contains)) && ModelFlowActors.Refusal(t, new FlowParties(employee, book.Initiator(flow.ModelKey, record))) is null);
        if (step is null) return (string?)p["unavailable"] == "skip" ? ActionOutcome.Done() : ActionOutcome.Refused(RefusalTexts.NotAvailable);
        var comment = invocation.Values.GetValueOrDefault("comment");
        if (WorkflowActionRules.ValidateAction(step.Action, comment) is { } reason) return ActionOutcome.Refused("comment", TranslatableText.Literal(reason));
        if (step.ByVote && flow.Status(current)!.Vote is { } vote)
        {
            book.Cast(flow.ModelKey, record, mine! with { Decision = step.Action == ModelFlow.CommentAct ? ModelFlow.CommentAct : step.Slug == vote.Approve ? "Approve" : "Reject", Who = invocation.UserName, When = DateTime.UtcNow });
            if (flow.Leaving(current, ModelFlowActors.Next(vote, book.Votes(flow.ModelKey, record))) is not { } decided) return ActionOutcome.Done();
            step = decided;
        }
        if (Voters(flow.Status(step.To)!, invocation) is not { } next) return ActionOutcome.Refused(ModelFlowActors.NoOneCanTakeThisStep(ModelFlowActors.NoParticipants));
        book.Take(flow.ModelKey, record, step.Slug, current, step.To, employee, comment);
        book.Ask(flow.ModelKey, record, next);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = record.ToString(CultureInfo.InvariantCulture), ["status"] = step.To });
    }
}
