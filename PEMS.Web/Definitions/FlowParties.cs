using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Application.ActorResolution;

namespace PEMS.Web.Definitions;

// Who takes part in a step of a model flow: the parties, the candidates, the open task and the votes.

// SCRUM-1287 (E1-B1 of SCRUM-1250): who acts in a model's flow, as the old engine decides it.
// - The actor is the employee of the signed-in user (Users.EmployeeId by user name, the query of RecordWorkflow's workflow.start), never the user name.
// - The initiator is the employee of the newest start row of the record's history: the row with no transition (the start, written by ModelFlows.StartedAsync), or a row of a transition marked
//   "start": true (a resubmit after a return that ended the old instance). A row carried over from the old engine (legacy: true) is never a start row (ruling 2 of the second review).
// - Separation of duties, both rules of the old engine, comparing employee ids: the explicit one, a transition's forbidInitiator (WorkflowRuntimeService.cs:383), and the implicit one, every step
//   that leaves a responsible status (:364). An actor without an employee or a record without an initiator employee is not checked by either (B2 adds the candidates and the no-employee rule).

// SCRUM-1304 (E1-B2): responsible statuses, ported from the old engine (WorkflowRuntimeService.cs:359-366, 505-551; PartCatalogueWorkflow.cs:91-120):
// - on every entry into a status (create, create-record, a move, a skip) a task row is written to [admin].[workflow-task] (role statuses too, as the old engine wrote a WorkflowInstanceStage for
//   every stage); leaving a status closes its open task, in the same transaction;
// - a responsible status resolves its actors once, on entry (<see cref="From"/>), and stores them as a snapshot in [admin].[workflow-candidate]; it is never
//   resolved again while the status is open. Resolved: the task and its candidates. Skipped (NOT_APPLICABLE): the skip transition is taken, with a history row "auto-skip: <reason>", its effects
//   run, and skips chain (at most 100). Failed (any other unusable result, or no resolver): the move that entered the status is refused and nothing is written;
// - only a selected candidate of the open task may act (no role and no admin bypass); an actor with no employee is refused, and so is the initiator (the implicit separation of duties);
// - a selected candidate passes row access for that record (ruling 3: the old workflow.execute applied none to the stage's candidates).

/// <summary>The employees on both sides of a step: the actor's and the flow initiator's (null when the user or the start has none).</summary>
public sealed record FlowParties(int? Actor, int? Initiator)
{
    /// <summary>SCRUM-1304: the record's open task with its candidates, read for a step that leaves a responsible status (null: none, or not read).</summary>
    public FlowTask? Task { get; init; }

    /// <summary>SCRUM-1399: the one role whose vote is cast (<see cref="ModelFlowActors.VoteAs"/>); null: any of the user's.</summary>
    public string? VoteAs { get; init; }
}

/// <summary>SCRUM-1304: one stored candidate of a task: the employee, whether the resolver selected them (only those act; the rest are kept for audit) and why.</summary>
public sealed record FlowCandidate(int Employee, bool Selected, string? Reason);

/// <summary>SCRUM-1304: one entry of a record into a status (a row of [admin].[workflow-task]), with its candidate snapshot (empty for a role status).</summary>
public sealed record FlowTask(int Id, string Status, DateTime EnteredAt, IReadOnlyList<FlowCandidate> Candidates);

public enum FlowResolutionKind { Resolved, Skipped, Failed }

/// <summary>SCRUM-1304: the actors of a responsible status (<see cref="ModelFlowActors.From"/>); <paramref name="Skip"/> is the transition a Skipped resolution takes.</summary>
public sealed record FlowResolution(FlowResolutionKind Kind, string State, IReadOnlyList<FlowCandidate> Candidates, string? SkipReason = null, string? Details = null, string? Skip = null)
{
    /// <summary>SCRUM-1386: the same with one more <paramref name="employee"/> who may take the step; alone when the rule found nobody or would leave the step out.</summary>
    public FlowResolution With(int? employee) => employee is not { } e || Candidates.Any(c => c.Employee == e && c.Selected) && Kind == FlowResolutionKind.Resolved ? this
        : new(FlowResolutionKind.Resolved, ActorResolutionStates.Resolved, [.. Candidates.Where(c => c.Employee != e), new FlowCandidate(e, true, "Assigned")], null, Details, Skip);
}

/// <summary>SCRUM-1304: what an entry into a status does to the database, so that <see cref="ModelFlowActors.EnterAsync"/> is tested over a fake.</summary>
/// <summary>SCRUM-1304 (E1-B11): one participant's vote on a vote status's open task.</summary>
public sealed record VoteSlot(int Id, string Participant, string Decision, string? Who, DateTime? When);

public interface IFlowEntry
{
    /// <summary>Resolves the actors of a responsible status (called once per entry).</summary>
    Task<FlowResolution> ResolveAsync(FlowStatus status, CancellationToken ct);

    /// <summary>Closes the open task of the status being left.</summary>
    Task CloseAsync(string left, CancellationToken ct);

    /// <summary>Writes the task of the status entered, with the candidates of a resolved responsible status (none for a role status).</summary>
    Task OpenAsync(FlowStatus status, FlowResolution? resolution, CancellationToken ct);

    /// <summary>SCRUM-1304 (E1-B11): the participants of a vote status (<c>role:</c>, <c>user:</c> or <c>employee:</c> and the name); none refuses the entry.</summary>
    Task<IReadOnlyList<string>> VotersAsync(FlowStatus status, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>SCRUM-1304 (E1-B11): writes one pending vote per participant on the task just opened.</summary>
    Task OpenVoteAsync(FlowStatus status, IReadOnlyList<string> voters, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Takes the skip transition of a Skipped status: the history row, the status move and the transition's effects; a refusal of an effect undoes the whole step.</summary>
    Task<ActionOutcome?> SkipAsync(FlowStatus status, FlowTransition skip, string reason, CancellationToken ct);
}

/// <summary>
/// SCRUM-1304 (E1-B2): publishing a model flow creates the platform responsibility rows of the owners its statuses declare (<see cref="PEMS.Persistence.Workflow.ResponsibilityRows"/>); an existing row is the customer's and is kept.
/// </summary>
public sealed class ModelFlowResponsiblesOnPublish(IServiceProvider services) : PEMS.Application.Definitions.IDefinitionPublished
{
    public async Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (appKey != "core" || kind != PEMS.Application.Definitions.SlugKinds.Workflow || !RecordSql.IsModelKey(key, out _, out _)) return [];
        if (await services.GetRequiredService<PEMS.Application.Definitions.IDefinitionStore>().GetPublishedAsync(kind, key, appKey, ct) is not { } published) return [];
        await PEMS.Persistence.Workflow.ResponsibilityRows.EnsureAsync(services.GetRequiredService<PEMSDbContext>(), PEMS.Persistence.Workflow.ResponsibilityRows.OfModelFlow(published.PayloadJson), ct);
        return [];
    }
}
