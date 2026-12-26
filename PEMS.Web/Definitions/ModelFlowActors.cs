using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Application.ActorResolution;

namespace PEMS.Web.Definitions;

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

/// <summary>SCRUM-1287: the actors of a model flow (see the file comment). The decisions are pure, so they are tested without a database.</summary>
public static class ModelFlowActors
{
    /// <summary>The start rows of one record, newest first: their transition, employee and legacy mark (a record has few; more than this many restarts is not expected).</summary>
    public const string StartRowsSelect = """
        SELECT TOP (20) [transition], [employee], [legacy] FROM [admin].[workflow-history]
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND ISNULL([legacy], 0) = 0 AND ([transition] IS NULL{0}) ORDER BY [id] DESC;
        """;

    /// <summary>The reason of the explicit rule, the old engine's text (WorkflowRuntimeService.cs:384).</summary>
    public static TranslatableText InitiatorMayNotTakeThisStep { get; } =
        Msg("Separation of duties: the workflow initiator cannot take this action.", "تفکیک وظایف: آغازکننده‌ی گردش‌کار نمی‌تواند این اقدام را انجام دهد.");

    /// <summary>SCRUM-1304: an actor with no employee may not act on a responsible status, the old engine's text (WorkflowRuntimeService.cs:363).</summary>
    public static TranslatableText KnownEmployeeOnly { get; } = Msg("You must be a known employee to act on this stage.", "برای اقدام روی این مرحله باید کارمند شناخته‌شده باشید.");

    /// <summary>SCRUM-1304: the actor is no selected candidate of the open task, the old engine's text (WorkflowRuntimeService.cs:373).</summary>
    public static TranslatableText NotACandidate { get; } = Msg("You do not have the role needed to act on the current stage of this workflow, or you have already acted.", "شما نقش لازم برای اقدام روی مرحله‌ی جاری این گردش‌کار را ندارید، یا قبلاً اقدام کرده‌اید.");

    /// <summary>SCRUM-1304: the most skips one entry takes in a row (the old engine's guard, WorkflowRuntimeService.cs:507).</summary>
    public const int MaxSkips = 100;

    /// <summary>SCRUM-1304 (E1-B11): the state of a vote status with no participant.</summary>
    public const string NoParticipants = "NO_PARTICIPANTS";

    public static readonly TranslatableText NoVote = Msg("You have no vote on this step, or you have already voted.", "در این گام رأی ندارید، یا قبلاً رأی داده‌اید.");

    public const string VoteInsert = """
        INSERT INTO [admin].[workflow-vote] ([task], [module], [model], [record], [status], [participant], [decision], [created-by]) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, N'Pending', @p6);
        """;

    public const string VoteSelect = """
        SELECT v.[id], v.[participant], v.[decision], v.[who], v.[when] FROM [admin].[workflow-vote] v JOIN [admin].[workflow-task] t ON t.[id] = v.[task]
        WHERE t.[module] = @p0 AND t.[model] = @p1 AND t.[record] = @p2 AND t.[status] = @p3 AND t.[closed-at] IS NULL ORDER BY v.[id];
        """;

    public const string VoteCast = """
        UPDATE [admin].[workflow-vote] SET [decision] = @p1, [comment] = @p2, [who] = @p3, [when] = SYSUTCDATETIME(), [updated-at] = SYSUTCDATETIME(), [updated-by] = @p3
        WHERE [id] = @p0 AND [decision] = N'Pending';
        """;

    /// <summary>SCRUM-1399: the value of a step that names the role whose vote is cast, for a user who votes in more than one.</summary>
    public const string VoteAs = "voteAs";

    /// <summary>The roles a user votes with: <paramref name="roles"/>, or only the one <paramref name="voteAs"/> names. It narrows, a role the user does not hold gives none.</summary>
    public static IReadOnlyCollection<string> VoteRoles(IReadOnlyCollection<string> roles, string? voteAs)
        => string.IsNullOrWhiteSpace(voteAs) ? roles : roles.Where(r => string.Equals(r, voteAs.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// SCRUM-1304 (E1-B11): the pending vote <paramref name="userName"/> casts: the first pending participant it is (its role, its user name or its employee); null when it has none or has
    /// already voted on this entry (a participant votes once). SCRUM-1250: with <paramref name="perRole"/> a user votes once for each pending role slot it holds (the old line per role).
    /// </summary>
    public static VoteSlot? Slot(IReadOnlyList<VoteSlot> slots, string? userName, IReadOnlyCollection<string> roles, int? employee, bool perRole = false, string? member = null)
    {
        if (userName is null) return null;
        if (!perRole && slots.Any(s => s.Decision != "Pending" && IsUser(s.Who))) return null;
        return slots.FirstOrDefault(s => s.Decision == "Pending" && IsMine(s.Participant));

        bool IsUser(string? name) => string.Equals(name, userName, StringComparison.OrdinalIgnoreCase);

        bool IsMine(string participant)
        {
            if (participant.StartsWith("role:", StringComparison.Ordinal)) return roles.Contains(participant[5..], StringComparer.OrdinalIgnoreCase);
            if (participant.StartsWith("user:", StringComparison.Ordinal)) return IsUser(participant[5..]);
            if (employee is { } e && participant == "employee:" + e.ToString(CultureInfo.InvariantCulture)) return true;
            return member is not null && string.Equals(participant, FlowVoteEach.Prefix + member, StringComparison.OrdinalIgnoreCase);   // SCRUM-1250 (G1): the group of the employee's value
        }
    }

    /// <summary>
    /// SCRUM-1250 (G1): the value of the <see cref="FlowVoteEach.Match"/> property of the actor's employee (an active one when the voters name an <see cref="FlowVoteEach.Active"/> property), which names the
    /// voter group the actor belongs to; null for no employee, an unknown entity or property, or an inactive employee (fail closed). The entity is read through the database model, never as free text.
    /// </summary>
    public static async Task<string?> MemberAsync(PEMSDbContext db, FlowVoteEach each, int? employee, CancellationToken ct)
    {
        if (employee is not { } id || RecordWhere.EntityKeyTable(each.Entity) is not { } table || !table.Columns.TryGetValue(each.Match, out var column)) return null;
        var active = "";
        if (each.Active is { } flag)
        {
            if (!table.Columns.TryGetValue(flag, out var activeColumn)) return null;
            active = $" AND {activeColumn} = 1";
        }
        var value = await RecordDb.ScalarAsync(db, $"SELECT TOP (1) {column} FROM {table.Table} WHERE {table.Key} = @p0{active};", [id], ct);
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    /// <summary>SCRUM-1304 (E1-B11): the step the votes take (the vote's approve or reject) (<see cref="FlowVotes.Decide"/>); null while they wait.</summary>
    public static string? Next(FlowVote vote, IReadOnlyList<VoteSlot> slots)
        => FlowVotes.Decide(vote.Strategy, vote.Minimum, slots) switch
        {
            "Approve" => vote.Approve,
            "Reject" => vote.Reject,
            ModelFlow.CommentAct => vote.Approve,
            _ => null,
        };

    /// <summary>
    /// SCRUM-1250 (G1): the review list of a record: the lines of the newest task of the flow's first vote status (open or closed, as the old review list kept its lines), as rows
    /// <c>value</c> (the voter group's value, a role or user), <c>title</c> (the label of the title entity's row for the value, else the value), <c>status</c> (Pending, Approve, Comment, Reject),
    /// <c>by</c> and <c>at</c>. Empty when the flow has no vote or none was opened.
    /// </summary>
    public static async Task<List<object>> VoteLinesAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, CancellationToken ct)
    {
        if (flow.Statuses.FirstOrDefault(s => s.Vote is not null) is not { } status || !RecordSql.IsModelKey(type.FlowKey, out var module, out var model)) return [];
        var lines = await RecordDb.RowsAsync(db, """
            SELECT v.[participant], v.[decision], v.[who], v.[when] FROM [admin].[workflow-vote] v JOIN [admin].[workflow-task] t ON t.[id] = v.[task]
            WHERE t.[module] = @p0 AND t.[model] = @p1 AND t.[record] = @p2 AND t.[status] = @p3
              AND t.[id] = (SELECT MAX(t2.[id]) FROM [admin].[workflow-task] t2 WHERE t2.[module] = @p0 AND t2.[model] = @p1 AND t2.[record] = @p2 AND t2.[status] = @p3) ORDER BY v.[id];
            """, [module, model, id, status.Slug], ["participant", "decision", "who", "when"], ct);
        var shown = lines.Select(line =>
        {
            var participant = line["participant"] as string ?? "";
            return (Value: participant[(participant.IndexOf(':') + 1)..], IsGroup: participant.StartsWith(FlowVoteEach.Prefix, StringComparison.Ordinal), Line: line);
        }).ToList();
        var titles = await TitlesAsync(db, status.Vote!.Each, shown.Where(v => v.IsGroup).Select(v => v.Value), ct);
        return shown.Select(v => (object)new Dictionary<string, object?>
        {
            ["value"] = v.Value, ["title"] = v.IsGroup ? titles.GetValueOrDefault(v.Value, v.Value) : v.Value,
            ["status"] = v.Line["decision"], ["by"] = v.Line["who"], ["at"] = v.Line["when"],
        }).ToList();
    }

    /// <summary>The labels of the voter groups in their title entity, by the value of the group; without the ones that have none.</summary>
    private static async Task<Dictionary<string, string>> TitlesAsync(PEMSDbContext db, FlowVoteEach? each, IEnumerable<string> values, CancellationToken ct)
    {
        var keys = values.Where(v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out _)).Distinct(StringComparer.Ordinal)
            .Select(v => (object?)int.Parse(v, CultureInfo.InvariantCulture)).ToList();
        if (keys.Count == 0 || each is not { TitleEntity: { } entity, TitleLabel: { } label }) return [];
        if (RecordWhere.EntityKeyTable(entity) is not { } table || !table.Columns.TryGetValue(label, out var title)) return [];
        var places = string.Join(", ", keys.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)));
        var rows = await RecordDb.RowsAsync(db, $"SELECT {table.Key}, {title} FROM {table.Table} WHERE {table.Key} IN ({places});", keys, ["key", "title"], ct);
        return rows.Where(r => r["title"] is string { Length: > 0 }).ToDictionary(r => Convert.ToString(r["key"], CultureInfo.InvariantCulture)!, r => (string)r["title"]!, StringComparer.Ordinal);
    }

    /// <summary>SCRUM-1304 (E1-B11): the votes of the open task of <paramref name="status"/>.</summary>
    public static async Task<IReadOnlyList<VoteSlot>> SlotsAsync(PEMSDbContext db, RecordType type, int id, string status, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        var rows = await RecordDb.RowsAsync(db, VoteSelect, [module, model, id, status], ["id", "participant", "decision", "who", "when"], ct);
        return rows.Select(r => new VoteSlot(Convert.ToInt32(r["id"], CultureInfo.InvariantCulture), r["participant"] as string ?? "", r["decision"] as string ?? "Pending", r["who"] as string, r["when"] as DateTime?)).ToList();
    }

    /// <summary>
    /// SCRUM-1304 (E1-B10): the owner of a status from its list: the first entry whose <c>when</c> holds over the record and the user (no <c>when</c> always holds; SCRUM-1417: one that cannot be
    /// worked out throws, so the next entry never takes its place); null when none holds.
    /// </summary>
    public static FlowResponsible? Pick(IReadOnlyList<FlowResponsible> actors, IReadOnlyDictionary<string, object?> row, string? userName, IReadOnlyCollection<string> roles, FlowUser? user = null)
    {
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = row.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal),
            ["user"] = (user ?? FlowUser.Of(userName, roles)).Root(),   // SCRUM-1250 (E5)
        }, DateTime.Now);
        foreach (var actor in actors)
        {
            if (actor.When is not { Length: > 0 } when) return actor;
            if (ExpressionCompiler.Compile(when, SlugWorkflowShape.ConditionRoots).EvaluateCondition(context)) return actor;
        }
        return null;
    }

    /// <summary>The reason of the implicit rule on a responsible status, the old engine's text (WorkflowRuntimeService.cs:365).</summary>
    public static TranslatableText InitiatorMayNotActOnApproval { get; } =
        Msg("Separation of duties: the workflow initiator cannot act on its approval stages.", "تفکیک وظایف: آغازکننده‌ی گردش‌کار نمی‌تواند روی مراحل تأیید آن اقدام کند.");

    /// <summary>
    /// The explicit rule: true (refused) when <paramref name="forbidInitiator"/> is set, the actor has an employee and it is the initiator's. No initiator employee means no check, as in the old engine.
    /// </summary>
    public static bool SeparationOfDuties(bool forbidInitiator, int? actorEmployee, int? initiatorEmployee)
        => forbidInitiator && Same(actorEmployee, initiatorEmployee);

    private static bool Same(int? actor, int? initiator) => actor.HasValue && initiator.HasValue && actor.Value == initiator.Value;

    /// <summary>Whether separation of duties refuses <paramref name="transition"/> to these parties: the implicit rule on a responsible status first, then the explicit one; null when neither does.</summary>
    public static FlowCheck? Refusal(FlowTransition transition, FlowParties parties)
    {
        if (transition.FromResponsible && Same(parties.Actor, parties.Initiator)) return new(false, true, InitiatorMayNotActOnApproval);
        return SeparationOfDuties(transition.ForbidInitiator, parties.Actor, parties.Initiator) ? new(false, true, InitiatorMayNotTakeThisStep) : null;
    }

    /// <summary>Whether a step needs the parties at all (so a flow without separation of duties reads nothing more).</summary>
    public static bool Needs(FlowTransition transition) => transition.ForbidInitiator || transition.FromResponsible;

    /// <summary>A start row: not carried over (legacy), and either the start (no transition) or a row of a transition of <paramref name="flow"/> marked <c>start</c>.</summary>
    public static bool IsStartRow(ModelFlow flow, IReadOnlyDictionary<string, object?> row)
    {
        if (Flag(row.GetValueOrDefault("legacy"))) return false;
        return row.GetValueOrDefault("transition") is not string { Length: > 0 } slug || flow.Transitions.Any(t => t.Slug == slug && t.Start);
    }

    /// <summary>The initiator: the employee of the newest start row of <paramref name="newestFirst"/> (null when that row has none, or there is no start row).</summary>
    public static int? Initiator(ModelFlow flow, IEnumerable<IReadOnlyDictionary<string, object?>> newestFirst)
        => newestFirst.FirstOrDefault(r => IsStartRow(flow, r)) is { } start ? Employee(start.GetValueOrDefault("employee")) : null;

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

    /// <summary>The employee of a user name: the same query as the old <c>workflow.start</c> (RecordWorkflow.cs:104); null for no user name, no such user or a user with no employee.</summary>
    public static async Task<int?> EmployeeOfAsync(PEMSDbContext db, string? userName, CancellationToken ct)
        => string.IsNullOrEmpty(userName) ? null : await db.Users.Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Whether a SQL Server error number says the history table or one of its columns is not made yet: 208 (invalid object name) or 207 (invalid column name). Only these mean "no
    /// initiator yet"; any other error (a timeout, a deadlock, a lost connection) is no answer, so the check fails closed and the step is not taken.
    /// </summary>
    public static bool NotMadeYet(int sqlErrorNumber) => sqlErrorNumber is 207 or 208;

    /// <summary>
    /// The initiator of one record from its history: null when the history table or its employee column is not made yet (<see cref="NotMadeYet"/>). Every other database error propagates, so a
    /// step with separation of duties fails (nothing is written) rather than being let through unchecked (SCRUM-1287 review: the old engine never skips silently).
    /// </summary>
    public static async Task<int?> InitiatorAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, CancellationToken ct) => Initiator(flow, await StartRowsAsync(db, flow, type, id, ct));

    /// <summary>The start rows of a record, newest first; none when the history table or its employee column is not made yet.</summary>
    private static async Task<IReadOnlyList<Dictionary<string, object?>>> StartRowsAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        var starts = flow.Transitions.Where(t => t.Start).Select(t => t.Slug).ToList();
        var list = starts.Count == 0 ? "" : $" OR [transition] IN ({string.Join(", ", starts.Select((_, i) => $"@p{(i + 3).ToString(CultureInfo.InvariantCulture)}"))})";
        try { return await RecordDb.RowsAsync(db, StartRowsSelect.Replace("{0}", list, StringComparison.Ordinal), [module, model, id, .. starts], ["transition", "employee", "legacy"], ct); }
        catch (SqlException e) when (NotMadeYet(e.Number)) { return []; }
    }

    /// <summary>SCRUM-1323 (G-2LEG): the lifecycles a transition may name: started in the flow, or carried over without a start.</summary>
    public const string FlowLifecycle = "flow", LegacyLifecycle = "legacy";

    /// <summary>SCRUM-1323 (G-2LEG): whether a record that <paramref name="started"/> (or not) is of the lifecycle <paramref name="lifecycle"/>; null is every record, an unknown name none.</summary>
    public static bool OfLifecycle(string? lifecycle, bool started) => lifecycle switch
    {
        null => true,
        FlowLifecycle => started,
        LegacyLifecycle => !started,
        _ => false,
    };

    /// <summary>
    /// SCRUM-1323 (G-2LEG): whether the record has a start row in the flow's history (<see cref="IsStartRow"/>: the start, a step marked <c>start</c>, never a carried-over row). The history table
    /// not made yet means nothing started (<see cref="NotMadeYet"/>); every other database error propagates, so the step fails closed.
    /// </summary>
    public static async Task<bool> StartedAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, CancellationToken ct) => (await StartRowsAsync(db, flow, type, id, ct)).Any(r => IsStartRow(flow, r));

    /// <summary>The parties of a step on record <paramref name="id"/> by <paramref name="userName"/>.</summary>
    /// <param name="withTask">SCRUM-1304: read the record's open task too (a step leaves a responsible status).</param>
    public static async Task<FlowParties> PartiesAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, string? userName, CancellationToken ct, bool withTask = false)
        => new(await EmployeeOfAsync(db, userName, ct), await InitiatorAsync(db, flow, type, id, ct)) { Task = withTask ? await OpenTaskAsync(db, type, id, ct) : null };

    // ---- SCRUM-1304 (E1-B2): responsible statuses

    /// <summary>
    /// Whether the actor may take a step that leaves a responsible status, in the old engine's order (WorkflowRuntimeService.cs:359-366): an actor with no employee is refused; the initiator is
    /// refused (offered, with the reason); then only a selected candidate of the open task of a status the step leaves may act: neither a role nor an admin passes. Null when the actor may.
    /// </summary>
    public static FlowCheck? MayAct(FlowTransition transition, FlowTask? openTask, int? actorEmployee, int? initiatorEmployee)
    {
        if (actorEmployee is not { } actor) return new(false, false, KnownEmployeeOnly);
        if (Same(actor, initiatorEmployee)) return new(false, true, InitiatorMayNotActOnApproval);
        return IsSelected(transition, openTask, actor) ? null : new(false, false, NotACandidate);
    }

    private static bool IsSelected(FlowTransition transition, FlowTask? openTask, int actor)
        => openTask is not null && transition.From.Contains(openTask.Status, StringComparer.Ordinal) && openTask.Candidates.Any(c => c.Selected && c.Employee == actor);

    /// <summary>The refusal of a Failed resolution, with the resolver's state.</summary>
    public static TranslatableText NoOneCanTakeThisStep(string state) => Msg($"No one can take this step: {state}.", $"کسی نمی‌تواند این گام را بردارد: {state}.");

    /// <summary>
    /// The entry of a record into <paramref name="status"/>, leaving <paramref name="left"/> (null on create): the open task of the status left is closed, then a role status gets its task and a
    /// responsible status is resolved once. Resolved: its task and candidates. Skipped: its skip transition is taken and the entry goes on in the status it reaches (at most <see cref="MaxSkips"/>).
    /// Failed: the refusal, and the caller undoes the whole move. Null when the entry is done.
    /// </summary>
    public static async Task<ActionOutcome?> EnterAsync(ModelFlow flow, string? left, string status, IFlowEntry entry, CancellationToken ct)
    {
        if (left is not null) await entry.CloseAsync(left, ct);
        for (var hop = 0; hop < MaxSkips; hop++)
        {
            if (flow.Status(status) is not { } s) return ActionOutcome.Refused(ModelFlows.NotSetUpText);
            if (s.Vote is not null)   // SCRUM-1304 (E1-B11): a vote status, its task and one pending vote per participant
            {
                var voters = await entry.VotersAsync(s, ct);
                if (voters.Count == 0 && s.Vote.EmptyApproves && flow.Leaving(s.Slug, s.Vote.Approve) is { } approved)   // SCRUM-1250 (G1): empty: approve, as the old stage with no participant was skipped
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
        return ActionOutcome.Refused(Msg("The automatic stage-skip loop exceeded its limit.", "حلقه‌ی Skip خودکار مراحل گردش‌کار از حد مجاز گذشت."));
    }

    /// <summary>The resolver's answer as a flow keeps it: not applicable takes the skip step, an answer nobody can act on fails, the rest are the candidates.</summary>
    public static FlowResolution From(ActorResolutionResult result, string? skip)
    {
        if (result.State == ActorResolutionStates.NotApplicable) return new(FlowResolutionKind.Skipped, result.State, [], result.SkipReason, result.ToJson(), skip);
        if (!result.IsUsable) return new(FlowResolutionKind.Failed, result.State, [], null, result.ToJson(), skip);
        var candidates = result.Candidates.Select(c => new FlowCandidate(c.EmployeeId, result.SelectedEmployeeIds.Contains(c.EmployeeId), c.Reason)).ToList();
        return new(FlowResolutionKind.Resolved, result.State, candidates, null, result.ToJson(), skip);
    }

    /// <summary>The facts the resolver reads: <c>record.&lt;slug&gt;</c> of each field of the row, as the record facts provider gives them (RecordWorkflowFacts).</summary>
    public static Dictionary<string, string?> Facts(RecordType type, IReadOnlyDictionary<string, object?> row)
    {
        var facts = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var f in type.Fields) facts["record." + f.Name] = row.GetValueOrDefault(f.Name) is { } v ? EntityJson.Show(RecordValues.Shown(v)) : null;
        return facts;
    }

    public const string TaskInsert = """
        IF OBJECT_ID(N'[admin].[workflow-task]', N'U') IS NOT NULL
        INSERT INTO [admin].[workflow-task] ([module], [model], [record], [status], [entered-at], [state], [details], [created-by]) OUTPUT INSERTED.[id] VALUES (@p0, @p1, @p2, @p3, SYSUTCDATETIME(), @p4, @p5, @p6);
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
        SELECT TOP (1) [id], [status], [entered-at] FROM [admin].[workflow-task] WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND [closed-at] IS NULL ORDER BY [id] DESC;
        """;

    public const string CandidateSelect = """
        SELECT [employee], [selected], [reason] FROM [admin].[workflow-candidate] WHERE [task] = @p0 ORDER BY [id];
        """;

    /// <summary>
    /// The open task of one record with its candidates; null when there is none or the task tables are not made yet (<see cref="NotMadeYet"/>; every other database error propagates, so a step
    /// on a responsible status fails closed).
    /// </summary>
    public static async Task<FlowTask?> OpenTaskAsync(PEMSDbContext db, RecordType type, int id, CancellationToken ct)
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
                    .Select(c => new FlowCandidate(Employee(c.GetValueOrDefault("employee"))!.Value, Flag(c.GetValueOrDefault("selected")), c.GetValueOrDefault("reason") as string)).ToList());
        }
        catch (SqlException e) when (NotMadeYet(e.Number)) { return null; }
    }

    public const string OpenEntriesSelect = """
        SELECT [entered-at] FROM [admin].[workflow-task] WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND [status] = @p3 AND [closed-at] IS NULL;
        """;

    /// <summary>SCRUM-1304 (E1-B3): when the record entered <paramref name="status"/>, from its open tasks (UTC); empty when none or the task table is not made yet.</summary>
    public static async Task<IReadOnlyList<DateTime>> OpenEntriesAsync(PEMSDbContext db, RecordType type, int id, string status, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        try { return (await RecordDb.RowsAsync(db, OpenEntriesSelect, [module, model, id, status], ["entered-at"], ct)).Select(r => r.GetValueOrDefault("entered-at")).OfType<DateTime>().ToList(); }
        catch (SqlException e) when (NotMadeYet(e.Number)) { return []; }
    }

    /// <summary>Ruling 3: whether <paramref name="userName"/> is a selected candidate of the record's open task, so that row access does not hide that record from them.</summary>
    public static async Task<bool> IsSelectedCandidateAsync(PEMSDbContext db, RecordType type, int id, string? userName, CancellationToken ct)
        => await EmployeeOfAsync(db, userName, ct) is { } actor && await OpenTaskAsync(db, type, id, ct) is { } task && task.Candidates.Any(c => c.Selected && c.Employee == actor);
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
