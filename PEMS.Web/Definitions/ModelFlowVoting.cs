using System.Data.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>A vote and the opening of a task by somebody who takes it.</summary>
public static partial class ModelFlows
{
    /// <summary>Allowed when the user has a pending vote on the open task of the status the step leaves; otherwise not offered.</summary>
    private static async Task<FlowCheck> VoteCheckAsync(IServiceProvider services, RecordType type, FlowTransition transition,
        IReadOnlyDictionary<string, object?> row,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } id || ModelFlow.StatusField(type) is not { } field
            || row.GetValueOrDefault(field.Name) is not string status)
            return new(false, false, ModelFlowActors.NoVote);
        var slots = await ModelFlowActors.SlotsAsync(db, type, id, status, ct);
        var employee = await ModelFlowActors.EmployeeOfAsync(db, userName, ct);
        var each = (await ForAsync(services, type, ct))?.Status(status)?.Vote?.Each;
        var member = each is null ? null : await ModelFlowActors.MemberAsync(db, each, employee, ct);
        return ModelFlowActors.Slot(slots, userName, roles, employee, transition.PerRoleVote, member) is null ? new(false, false, ModelFlowActors.NoVote)
            : FlowCheck.Yes;
    }

    /// <summary>Whether the flow of the record does not run: it was not started, or it has ended.</summary>
    public static async Task<bool> IdleAsync(IServiceProvider services, RecordType type, int id, CancellationToken ct)
        => await ForAsync(services, type, ct) is { } flow && ModelFlow.StatusField(type) is { } field
            && await FlowPlace.RowAsync(services.GetRequiredService<PEMSDbContext>(), type, id, ct) is { } row
                && flow.Idle(flow.At(type, row.GetValueOrDefault(field.Name)));

    /// <summary>
    /// casts the user's vote (Approve for the vote's approve step, Reject for its reject step) and, when the votes decide (<see cref="FlowVotes.Decide"/>),
    /// takes the step they decide in the same transaction; while they wait, the record stays where it is.
    /// </summary>
    private static async Task<ActionOutcome> VoteAsync(FlowMove move, FlowTransition transition, FlowVote vote, CancellationToken ct)
    {
        var (services, db, type, id, _, _, invocation) = move.On;
        var (current, actor) = (move.Current, move.Actor);
        var slots = await ModelFlowActors.SlotsAsync(db, type, id, current ?? "", ct);
        var member = vote.Each is null ? null : await ModelFlowActors.MemberAsync(db, vote.Each, actor, ct);
        var roles = ModelFlowActors.VoteRoles(invocation.Roles, invocation.Values.GetValueOrDefault(ModelFlowActors.VoteAs));
        if (ModelFlowActors.Slot(slots, invocation.UserName, roles, actor, vote.PerRole, member) is not { } slot)
            return ActionOutcome.Refused(ModelFlowActors.NoVote);
        var decision = transition.Slug == vote.Approve ? "Approve" : "Reject";
        if (transition.Action == ModelFlow.CommentAct) decision = ModelFlow.CommentAct;
        // the posted decision is one of the choices; a comment is a response that does not reject (the approve step records it as Comment)
        if (vote.Choices is { } choices)
        {
            var asked = invocation.Values.GetValueOrDefault("decision")?.Trim().ToLowerInvariant();
            if (asked is { Length: > 0 } && (!choices.Contains(asked) || (asked == "reject") != (decision == "Reject")))
                return ActionOutcome.Refused("decision",
                    Msg("The decision is not one of the choices of this vote.", "تصمیم یکی از گزینه‌های این رأی‌گیری نیست."));
            if (asked == "comment") decision = "Comment";
        }
        if (await RecordDb.ExecuteAsync(db, ModelFlowActors.VoteCast, [slot.Id, decision, move.Comment, invocation.UserName], ct) == 0)
            return ActionOutcome.Refused(ModelFlowActors.NoVote);
        // the step's effects with this vote (the deciding vote does not run them twice)
        if (vote.EachVote && await RunEffectsAsync(move.On, transition, current, transition.Effects, ct) is { } refused) return refused;
        var next = ModelFlowActors.Next(vote, await ModelFlowActors.SlotsAsync(db, type, id, current ?? "", ct));
        if (next is null || move.Flow.Leaving(current, next) is not { } decided) return DoneAt(id, move.Stored);
        var same = decided.Slug == transition.Slug;
        return await TakeAsync(move, same ? transition : decided, ct, effects: !(vote.EachVote && same));
    }

    /// <summary>
    /// The move itself, in the caller's transaction: the status, the computed fields and rollups, the effects in their order, the history row and the entry
    /// into the new status. A refusal leaves the transaction for the caller to undo.
    /// </summary>
    private static async Task<ActionOutcome> TakeAsync(FlowMove move, FlowTransition transition, CancellationToken ct, bool effects = true)
    {
        var (services, db, type, id, row, field, invocation) = move.On;
        var (flow, current, initiator) = (move.Flow, move.Current, move.Initiator);
        // a timer too
        if (transition.Beside is { } beside && await beside.RefusalAsync(services, type, id, ct) is { } waits) return ActionOutcome.Refused(waits);
        // the whole route first; a step may end in its route's "otherwise" instead
        if (transition.Route is not null)
        {
            var entry = new FlowEntry(services, db, type, row, field, initiator, invocation) { Flow = flow };
            var (chosen, unrouted) = await ModelFlowRouting.ChooseAsync(services, db, flow, type, id, row, transition, entry, invocation, ct);
            if (unrouted is not null) return unrouted;
            transition = chosen;
        }
        // the move, only from the status that was read (a second click or another user in between changes nothing)
        if (!await FlowPlace.MoveAsync(db, type, field, id, move.Stored, transition.To, invocation.UserName, ct))
            return ActionOutcome.Refused(RefusalTexts.Stale);
        var before = new Dictionary<string, object?>(row, StringComparer.Ordinal);
        row[field.Name] = transition.To;
        // the computed fields and the parents' rollups follow the move (RecordWrites, no save rule, as a move never ran them)
        if (type.Beside is null && await RecordWrites.AfterStatusMoveAsync(services, db, type, before, row, invocation.UserName, ct) is { } uncomputable)
            return uncomputable;

        // the transaction is undone (own is disposed uncommitted)
        if (effects && await RunEffectsAsync(move.On, transition, current, transition.Effects, ct) is { } refused) return refused;

        var role = transition.Roles.FirstOrDefault(r => invocation.Roles.Contains(r, StringComparer.OrdinalIgnoreCase));
        // a settle effect may land the record in another status than the step's target
        var landed = row.GetValueOrDefault(field.Name) as string ?? transition.To;
        await WriteHistoryAsync(db, type, id, transition.Slug, current, landed, move.Comment, role, invocation.UserName, move.Actor, ct, transition.Action);
        // the task of the status left is closed and the status entered gets its own (its candidates, or its skips); a Failed resolution undoes the whole move
        if (await EnterAsync(services, db, flow, type, row, current, landed, initiator, invocation, ct, transition) is { } unentered) return unentered;
        return DoneAt(id, row.GetValueOrDefault(field.Name) as string ?? transition.To);
    }
}
