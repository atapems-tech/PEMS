using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Application.ActorResolution;

namespace PEMS.Web.Definitions;

/// <summary>The actors of a model flow (see the file comment). The decisions are pure, so they are tested without a database.</summary>
public static partial class ModelFlowActors
{
    /// <summary>The start rows of one record, newest first: their transition, employee and legacy mark (a record has few; more than this many restarts is not
    /// expected).</summary>
    public const string StartRowsSelect = """
        SELECT TOP (20) [transition], [employee], [legacy], [created-by] FROM [admin].[workflow-history]
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND ISNULL([legacy], 0) = 0 AND ([transition] IS NULL{0}) ORDER BY [id] DESC;
        """;

    /// <summary>The reason of the explicit rule.</summary>
    public static TranslatableText InitiatorMayNotTakeThisStep { get; } =
        EngineText("model.separationDutiesWorkflowInitiatorCannot");

    /// <summary>An actor with no employee may not act on a responsible status.</summary>
    public static TranslatableText KnownEmployeeOnly { get;
        } = EngineText("model.youMustKnownEmployeeAct");

    /// <summary>The actor is no selected candidate of the open task.</summary>
    public static TranslatableText NotACandidate { get;
        } = EngineText("model.youDoNotHaveRole");

    /// <summary>The most skips one entry takes in a row.</summary>
    public const int MaxSkips = 100;

    /// <summary>The step the votes take (the vote's approve or reject) (<see cref="FlowVotes.Decide"/>); null while they wait.</summary>
    public static string? Next(FlowVote vote, IReadOnlyList<VoteSlot> slots)
        => FlowVotes.Decide(vote.Strategy, vote.Minimum, slots) switch
        {
            "Approve" => vote.Approve,
            "Reject" => vote.Reject,
            ModelFlow.CommentAct => vote.Approve,
            _ => null,
        };

    /// <summary>The owner of a status from its list: the first entry whose <c>when</c> holds over the record and the user (no <c>when</c> always holds; One
    /// that cannot be worked out throws, so the next entry never takes its place).</summary>
    public static FlowResponsible? Pick(IReadOnlyList<FlowResponsible> actors, IReadOnlyDictionary<string, object?> row, string? userName,
        IReadOnlyCollection<string> roles, FlowUser? user = null)
    {
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = RecordValues.InFlow(row),
            ["user"] = (user ?? FlowUser.Of(userName, roles)).Root(),
        }, Clock.Now);
        foreach (var actor in actors)
        {
            if (actor.When is not { Length: > 0 } when) return actor;
            if (ExpressionCompiler.Compile(when, SlugWorkflowShape.ConditionRoots).EvaluateCondition(context)) return actor;
        }
        return null;
    }

    /// <summary>The reason of the implicit rule on a responsible status.</summary>
    public static TranslatableText InitiatorMayNotActOnApproval { get; } =
        EngineText("model.separationDutiesWorkflowInitiatorCannotAct");

    /// <summary>The explicit rule: true (refused) when <paramref name="forbidInitiator"/> is set, the actor has an employee and it is the
    /// initiator's.</summary>
    public static bool SeparationOfDuties(bool forbidInitiator, int? actorEmployee, int? initiatorEmployee)
        => forbidInitiator && Same(actorEmployee, initiatorEmployee);

    private static bool Same(int? actor, int? initiator) => actor.HasValue && initiator.HasValue && actor.Value == initiator.Value;

    /// <summary>Whether separation of duties refuses <paramref name="transition"/> to these parties: the implicit rule on a responsible status first, then the
    /// explicit one; null when neither does.</summary>
    public static FlowCheck? Refusal(FlowTransition transition, FlowParties parties)
    {
        if (transition.FromResponsible && (parties.Own || Same(parties.Actor, parties.Initiator))) return new(false, true, InitiatorMayNotActOnApproval);
        return SeparationOfDuties(transition.ForbidInitiator, parties.Actor, parties.Initiator) || transition.ForbidInitiator && parties.Own
            ? new(false, true, InitiatorMayNotTakeThisStep) : null;
    }

    /// <summary>Whether a step needs the parties at all (so a flow without separation of duties reads nothing more).</summary>
    public static bool Needs(FlowTransition transition) => transition.ForbidInitiator || transition.FromResponsible;

    /// <summary>A start row: not carried over (legacy), and either the start (no transition) or a row of a transition of <paramref name="flow"/> marked
    /// <c>start</c>.</summary>
    public static bool IsStartRow(ModelFlow flow, IReadOnlyDictionary<string, object?> row)
    {
        if (Flag(row.GetValueOrDefault("legacy"))) return false;
        return row.GetValueOrDefault("transition") is not string { Length: > 0 } slug || flow.Transitions.Any(t => t.Slug == slug && t.Start);
    }

    /// <summary>The initiator: the employee of the newest start row of <paramref name="newestFirst"/> (null when that row has none, or there is no start
    /// row).</summary>
    public static int? Initiator(ModelFlow flow, IEnumerable<IReadOnlyDictionary<string, object?>> newestFirst) => Start(flow, newestFirst).Employee;

    /// <summary>Who started the flow: the employee and the user name of the newest start row.</summary>
    public static FlowStarter Start(ModelFlow flow, IEnumerable<IReadOnlyDictionary<string, object?>> newestFirst)
        => newestFirst.FirstOrDefault(r => IsStartRow(flow, r)) is { } start
            ? new(Employee(start.GetValueOrDefault("employee")), start.GetValueOrDefault("created-by") as string) : new(null, null);

    /// <summary>The employee id of a stored value (int, or a wider number as a reader may give it); null for none.</summary>
    public static int? Employee(object? value) => value switch
    {
        null or DBNull => null,
        int i => i,
        IConvertible c => c.ToInt32(CultureInfo.InvariantCulture),
        _ => null,
    };

    private static bool Flag(object? value) => value switch
    {
        bool b => b,
        null or DBNull => false,
        IConvertible c => c.ToInt32(CultureInfo.InvariantCulture) != 0,
        _ => false,
    };

    /// <summary>The employee of a user name; null for no user name, no such user or a user with no
    /// employee.</summary>
    public static async Task<int?> EmployeeOfAsync(PEMSDbContext db, string? userName, CancellationToken ct)
        => string.IsNullOrEmpty(userName) ? null : await db.Users.Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);

    /// <summary>Whether a SQL Server error number says the history table or one of its columns is not made yet: 208 (invalid object name) or 207 (invalid
    /// column name). Only these mean "no initiator yet"; any other error (a timeout, a deadlock, a lost connection) is no answer, so the check fails closed and
    /// the step is not taken.</summary>
    public static bool NotMadeYet(int sqlErrorNumber) => sqlErrorNumber is 207 or 208;

    /// <summary>The initiator of one record from its history: null when the history table or its employee column is not made yet (<see cref="NotMadeYet"/>).
    /// Every other database error propagates, so a step with separation of duties fails (nothing is written) rather than being let through unchecked.</summary>
    public static async Task<int?> InitiatorAsync(PEMSDbContext db, ModelFlow flow, RecordModel type, int id, CancellationToken ct)
        => (await StarterAsync(db, flow, type, id, ct)).Employee;

    /// <summary><see cref="InitiatorAsync"/> with the user name.</summary>
    public static async Task<FlowStarter> StarterAsync(PEMSDbContext db, ModelFlow flow, RecordModel type, int id, CancellationToken ct)
        => Start(flow, await StartRowsAsync(db, flow, type, id, ct));

    private static async Task<IReadOnlyList<Dictionary<string, object?>>> StartRowsAsync(PEMSDbContext db, ModelFlow flow, RecordModel type, int id,
        CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        var starts = flow.Transitions.Where(t => t.Start).Select(t => t.Slug).ToList();
        var parameters = new List<object?> { module, model, id };
        var list = starts.Count == 0 ? "" : $" OR [transition] IN ({string.Join(", ", starts.Select(s => RecordDb.Param(parameters, s)))})";
        try { return await RecordDb.RowsAsync(db, StartRowsSelect.Replace("{0}", list, StringComparison.Ordinal), parameters,
            ["transition", "employee", "legacy", "created-by"], ct); }
        catch (SqlException e) when (NotMadeYet(e.Number)) { return []; }
    }

    /// <summary>The lifecycles a transition may name: started in the flow, or carried over without a start.</summary>
    public const string FlowLifecycle = "flow", LegacyLifecycle = "legacy";

    /// <summary>Whether a record that <paramref name="started"/> (or not) is of the lifecycle <paramref name="lifecycle"/>; null is every record, an unknown
    /// name none.</summary>
    public static bool OfLifecycle(string? lifecycle, bool started) => lifecycle switch
    {
        null => true,
        FlowLifecycle => started,
        LegacyLifecycle => !started,
        _ => false,
    };

    /// <summary>Whether the record has a start row in the flow's history (<see cref="IsStartRow"/>: the start, a step marked <c>start</c>, never a carried-over
    /// row). The history table not made yet means nothing started (<see cref="NotMadeYet"/>); every other database error propagates, so the step fails
    /// closed.</summary>
    public static async Task<bool> StartedAsync(PEMSDbContext db, ModelFlow flow, RecordModel type, int id, CancellationToken ct)
        => (await StartRowsAsync(db, flow, type, id, ct)).Any(r => IsStartRow(flow, r));

    public static async Task<FlowParties> PartiesAsync(PEMSDbContext db, ModelFlow flow, RecordModel type, int id, string? userName, CancellationToken ct,
        bool withTask = false)
        => new FlowParties(await EmployeeOfAsync(db, userName, ct), null) { Task = withTask ? await OpenTaskAsync(db, type, id, ct) : null }
            .With(await StarterAsync(db, flow, type, id, ct), userName);

    // ---- responsible statuses

    /// <summary>Whether the actor may take a step that leaves a responsible status: an actor with no employee is refused; the initiator is refused (offered,
    /// with the reason). Null when the actor may.</summary>
    public static FlowCheck? MayAct(FlowTransition transition, FlowTask? openTask, int? actorEmployee, int? initiatorEmployee)
    {
        if (actorEmployee is not { } actor) return new(false, false, KnownEmployeeOnly);
        if (Same(actor, initiatorEmployee)) return new(false, true, InitiatorMayNotActOnApproval);
        return IsSelected(transition, openTask, actor) ? null : new(false, false, NotACandidate);
    }

    private static bool IsSelected(FlowTransition transition, FlowTask? openTask, int actor)
        => openTask is not null && transition.From.Contains(openTask.Status, StringComparer.Ordinal)
            && openTask.Candidates.Any(c => c.Selected && c.Employee == actor);

    /// <summary>The refusal of a Failed resolution, with the resolver's state.</summary>
    public static TranslatableText NoOneCanTakeThisStep(string state)
        => EngineText("model.noOneCanTakeStep", state);

    /// <summary>The entry of a record into <paramref name="status"/>, leaving <paramref name="left"/> (null on create): the open task of the status left is
    /// closed, then a role status gets its task and a responsible status is resolved once. Null when the entry is done.</summary>
    public static async Task<ActionOutcome?> EnterAsync(ModelFlow flow, string? left, string status, IFlowEntry entry, CancellationToken ct)
    {
        if (left is not null) await entry.CloseAsync(left, ct);
        for (var hop = 0; hop < MaxSkips; hop++)
        {
            if (flow.Status(status) is not { } s) return ActionOutcome.Refused(ModelFlows.NotSetUpText);
            if (s.Vote is not null)   // a vote status, its task and one pending vote per participant
            {
                var voters = await entry.VotersAsync(s, ct);
                // empty: approve
                if (voters.Count == 0 && s.Vote.EmptyApproves && flow.Leaving(s.Slug, s.Vote.Approve) is { } approved)
                {
                    if (await entry.SkipAsync(s, approved, NoParticipants, ct) is { } failed) return failed;
                    status = approved.To;
                    continue;
                }
                if (voters.Count == 0) return ActionOutcome.Refused(NoOneCanTakeThisStep(NoParticipants));
                await entry.OpenAsync(s, null, ct);
                await entry.OpenVoteAsync(s, voters, ct);
                return null;
            }
            if (!s.Responsible) { await entry.OpenAsync(s, null, ct); return null; }
            var resolution = await entry.ResolveAsync(s, ct);
            switch (resolution.Kind)
            {
                case FlowResolutionKind.Failed:
                    return ActionOutcome.Refused(NoOneCanTakeThisStep(resolution.State));
                case FlowResolutionKind.Resolved:
                    await entry.OpenAsync(s, resolution, ct);
                    return null;
            }
            if (flow.Leaving(s.Slug, resolution.Skip ?? s.Actors.FirstOrDefault()?.Skip) is not { } skip)
                return ActionOutcome.Refused(ModelFlows.NotSetUpText);
            if (await entry.SkipAsync(s, skip, resolution.SkipReason ?? "NotApplicable", ct) is { } refused) return refused;
            status = skip.To;
        }
        return ActionOutcome.Refused(EngineText("model.automaticStageSkipLoopExceeded"));
    }

    /// <summary>The resolver's answer as a flow keeps it: not applicable takes the skip step, an answer nobody can act on fails, the rest are the
    /// candidates.</summary>
    public static FlowResolution From(ActorResolutionResult result, string? skip)
    {
        if (result.State == ActorResolutionStates.NotApplicable)
            return new(FlowResolutionKind.Skipped, result.State, [], result.SkipReason, result.ToJson(), skip);
        if (!result.IsUsable) return new(FlowResolutionKind.Failed, result.State, [], null, result.ToJson(), skip);
        var candidates = result.Candidates.Select(c => new FlowCandidate(c.EmployeeId, result.SelectedEmployeeIds.Contains(c.EmployeeId), c.Reason)).ToList();
        return new(FlowResolutionKind.Resolved, result.State, candidates, null, result.ToJson(), skip);
    }

    /// <summary>The facts the resolver reads: <c>record.&lt;slug&gt;</c> of each field of the row, as the record facts provider gives them.</summary>
    public static Dictionary<string, string?> Facts(RecordModel type, IReadOnlyDictionary<string, object?> row)
    {
        var facts = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var f in type.Fields) facts["record." + f.Name] = row.GetValueOrDefault(f.Name) is { } v ? EntityJson.Show(RecordValues.Shown(v)) : null;
        return facts;
    }

    public const string TaskInsert = """
        IF OBJECT_ID(N'[admin].[workflow-task]', N'U') IS NOT NULL
        INSERT INTO [admin].[workflow-task] ([module], [model], [record], [status], [entered-at], [state], [details], [created-by]) OUTPUT INSERTED.[id]
        VALUES (@p0, @p1, @p2, @p3, SYSUTCDATETIME(), @p4, @p5, @p6);
        """;

    public const string CandidateInsert = """
        INSERT INTO [admin].[workflow-candidate] ([task], [employee], [selected], [reason], [created-by]) VALUES (@p0, @p1, @p2, @p3, @p4);
        """;

    public const string TaskClose = """
        IF OBJECT_ID(N'[admin].[workflow-task]', N'U') IS NOT NULL
        UPDATE [admin].[workflow-task] SET [closed-at] = SYSUTCDATETIME(), [updated-at] = SYSUTCDATETIME(), [updated-by] = @p4
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND [status] = @p3 AND [closed-at] IS NULL;
        """;

    public const string OpenTaskSelect = """
        SELECT TOP (1) [id], [status], [entered-at] FROM [admin].[workflow-task]
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND [closed-at] IS NULL ORDER BY [id] DESC;
        """;

    public const string CandidateSelect = """
        SELECT [employee], [selected], [reason] FROM [admin].[workflow-candidate] WHERE [task] = @p0 ORDER BY [id];
        """;

    /// <summary>The open task of one record with its candidates; null when there is none or the task tables are not made yet (<see cref="NotMadeYet"/>; every
    /// other database error propagates, so a step on a responsible status fails closed).</summary>
    public static async Task<FlowTask?> OpenTaskAsync(PEMSDbContext db, RecordModel type, int id, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        try
        {
            if ((await RecordDb.RowsAsync(db, OpenTaskSelect, [module, model, id], ["id", "status", "entered-at"], ct)).FirstOrDefault() is not { } task
                || Employee(task.GetValueOrDefault("id")) is not { } taskId)
                return null;
            var candidates = await RecordDb.RowsAsync(db, CandidateSelect, [taskId], ["employee", "selected", "reason"], ct);
            return new FlowTask(taskId, task.GetValueOrDefault("status") as string ?? "", task.GetValueOrDefault("entered-at") is DateTime at ? at : default,
                candidates.Where(c => Employee(c.GetValueOrDefault("employee")) is not null)
                    .Select(c => new FlowCandidate(Employee(c.GetValueOrDefault("employee"))!.Value, Flag(c.GetValueOrDefault("selected")),
                        c.GetValueOrDefault("reason") as string)).ToList());
        }
        catch (SqlException e) when (NotMadeYet(e.Number)) { return null; }
    }

    public const string OpenEntriesSelect = """
        SELECT [entered-at] FROM [admin].[workflow-task] WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND [status] = @p3 AND [closed-at] IS NULL;
        """;

    /// <summary>When the record entered <paramref name="status"/>, from its open tasks (UTC); empty when none or the task table is not made yet.</summary>
    public static async Task<IReadOnlyList<DateTime>> OpenEntriesAsync(PEMSDbContext db, RecordModel type, int id, string status, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        try { return (await RecordDb.RowsAsync(db, OpenEntriesSelect, [module, model, id, status], ["entered-at"], ct))
            .Select(r => r.GetValueOrDefault("entered-at")).OfType<DateTime>().ToList(); }
        catch (SqlException e) when (NotMadeYet(e.Number)) { return []; }
    }

    /// <summary>Ruling 3: whether <paramref name="userName"/> is a selected candidate of the record's open task, so that row access does not hide that record
    /// from them.</summary>
    public static async Task<bool> IsSelectedCandidateAsync(PEMSDbContext db, RecordModel type, int id, string? userName, CancellationToken ct)
        => await EmployeeOfAsync(db, userName, ct) is { } actor && await OpenTaskAsync(db, type, id, ct) is { } task
            && task.Candidates.Any(c => c.Selected && c.Employee == actor);
}
