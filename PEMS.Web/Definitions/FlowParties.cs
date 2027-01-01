using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Application.ActorResolution;

namespace PEMS.Web.Definitions;

// Who takes part in a step of a model flow: the parties, the candidates, the open task and the votes.

// The actor is the employee of the signed-in user, never the user name; the initiator is the employee of the newest start row of the record's history. A row
// carried over from the older engine (legacy: true) is never a start row. Separation of duties compares employee ids.

/// <summary>The employees on both sides of a step: the actor's and the flow initiator's (null when the user or the start has none).</summary>
public sealed record FlowParties(int? Actor, int? Initiator)
{
    /// <summary>The record's open task with its candidates, read for a step that leaves a responsible status (null: none, or not read).</summary>
    public FlowTask? Task { get; init; }

    /// <summary>The one role whose vote is cast (<see cref="ModelFlowActors.VoteAs"/>); null: any of the user's.</summary>
    public string? VoteAs { get; init; }

    /// <summary>The user of the step started the flow: known by the user name, so it holds for a user with no employee too.</summary>
    public bool Own { get; init; }

    public FlowParties With(FlowStarter starter, string? userName)
        => this with { Initiator = starter.Employee, Own = !string.IsNullOrEmpty(userName) && string.Equals(starter.User, userName, StringComparison.OrdinalIgnoreCase) };
}

/// <summary>Who started a flow, as its history keeps it.</summary>
public sealed record FlowStarter(int? Employee, string? User);

/// <summary>One stored candidate of a task: the employee, whether the resolver selected them (only those act; the rest are kept for audit) and why.</summary>
public sealed record FlowCandidate(int Employee, bool Selected, string? Reason);

/// <summary>One entry of a record into a status (a row of [admin].[workflow-task]), with its candidate snapshot (empty for a role status).</summary>
public sealed record FlowTask(int Id, string Status, DateTime EnteredAt, IReadOnlyList<FlowCandidate> Candidates);

public enum FlowResolutionKind { Resolved, Skipped, Failed }

/// <summary>The actors of a responsible status (<see cref="ModelFlowActors.From"/>); <paramref name="Skip"/> is the transition a Skipped resolution
/// takes.</summary>
public sealed record FlowResolution(FlowResolutionKind Kind, string State, IReadOnlyList<FlowCandidate> Candidates, string? SkipReason = null,
    string? Details = null, string? Skip = null)
{
    /// <summary>The same with one more <paramref name="employee"/> who may take the step; alone when the rule found nobody or would leave the step
    /// out.</summary>
    public FlowResolution With(int? employee) => employee is not { } e || Candidates.Any(c => c.Employee == e && c.Selected)
        && Kind == FlowResolutionKind.Resolved ? this
        : new(FlowResolutionKind.Resolved, ActorResolutionStates.Resolved, [.. Candidates.Where(c => c.Employee != e), new FlowCandidate(e, true, "Assigned")],
            null, Details, Skip);
}

/// <summary>What an entry into a status does to the database, so that <see cref="ModelFlowActors.EnterAsync"/> is tested over a fake.</summary>
public sealed record VoteSlot(int Id, string Participant, string Decision, string? Who, DateTime? When);

public interface IFlowEntry
{
    /// <summary>Resolves the actors of a responsible status (called once per entry).</summary>
    Task<FlowResolution> ResolveAsync(FlowStatus status, CancellationToken ct);

    Task CloseAsync(string left, CancellationToken ct);

    /// <summary>Writes the task of the status entered, with the candidates of a resolved responsible status (none for a role status).</summary>
    Task OpenAsync(FlowStatus status, FlowResolution? resolution, CancellationToken ct);

    /// <summary>The participants of a vote status (<c>role:</c>, <c>user:</c> or <c>employee:</c> and the name); none refuses the entry.</summary>
    Task<IReadOnlyList<string>> VotersAsync(FlowStatus status, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>Writes one pending vote per participant on the task just opened.</summary>
    Task OpenVoteAsync(FlowStatus status, IReadOnlyList<string> voters, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Takes the skip transition of a Skipped status: the history row, the status move and the transition's effects; a refusal of an effect undoes the
    /// whole step.</summary>
    Task<ActionOutcome?> SkipAsync(FlowStatus status, FlowTransition skip, string reason, CancellationToken ct);
}

/// <summary>Publishing a model flow creates the platform responsibility rows of the owners its statuses declare
/// (<see cref="PEMS.Persistence.Workflow.ResponsibilityRows"/>); an existing row is the customer's and is kept.</summary>
public sealed class ModelFlowResponsiblesOnPublish(IServiceProvider services) : PEMS.Application.Definitions.IDefinitionPublished
{
    public async Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (appKey != "core" || kind != PEMS.Application.Definitions.DefinitionSections.Flow || !RecordSql.IsModelKey(key, out _, out _)) return [];
        if (await services.GetRequiredService<PEMS.Application.Definitions.IDefinitionStore>()
            .GetPublishedAsync(PEMS.Application.Definitions.SlugKinds.Flow, key, appKey, ct) is not { } published) return [];
        await PEMS.Persistence.Workflow.ResponsibilityRows.EnsureAsync(services.GetRequiredService<PEMSDbContext>(),
            PEMS.Persistence.Workflow.ResponsibilityRows.OfModelFlow(published.PayloadJson), ct);
        return [];
    }
}
