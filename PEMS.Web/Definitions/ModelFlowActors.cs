using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1287 (E1-B1 of SCRUM-1250): who acts in a model's flow, as the old engine decides it (PEMS.WorkflowPlatform WorkflowRuntimeService.ExecuteActionAsync).
// - The actor is the employee of the signed-in user (Users.EmployeeId by user name, the query of RecordWorkflow's workflow.start), never the user name.
// - The initiator is the employee of the newest start row of the record's history: the row with no transition (the start, written by ModelFlows.StartedAsync), or a row of a transition marked
//   "start": true (a resubmit after a return that ended the old instance). A row carried over from the old engine (legacy: true) is never a start row (ruling 2 of the second review).
// - Separation of duties, both rules of the old engine, comparing employee ids: the explicit one, a transition's forbidInitiator (WorkflowRuntimeService.cs:383), and the implicit one, every step
//   that leaves a responsible status (:364). An actor without an employee or a record without an initiator employee is not checked by either (B2 adds the candidates and the no-employee rule).

/// <summary>The employees on both sides of a step: the actor's and the flow initiator's (null when the user or the start has none).</summary>
public sealed record FlowParties(int? Actor, int? Initiator);

/// <summary>SCRUM-1287: the actors of a model flow (see the file comment). The decisions are pure, so they are tested without a database.</summary>
public static class ModelFlowActors
{
    /// <summary>The start rows of one record, newest first: their transition, employee and legacy mark (a record has few; more than this many restarts is not expected).</summary>
    public const string StartRowsSelect = """
        SELECT TOP (20) [transition], [employee], [legacy] FROM [admin].[workflow-history]
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND ISNULL([legacy], 0) = 0 AND ([transition] IS NULL{0}) ORDER BY [id] DESC;
        """;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>The reason of the explicit rule, the old engine's text (WorkflowRuntimeService.cs:384).</summary>
    public static TranslatableText InitiatorMayNotTakeThisStep { get; } =
        Msg("Separation of duties: the workflow initiator cannot take this action.", "تفکیک وظایف: آغازکننده‌ی گردش‌کار نمی‌تواند این اقدام را انجام دهد.");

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
    public static async Task<int?> InitiatorAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var starts = flow.Transitions.Where(t => t.Start).Select(t => t.Slug).ToList();
        var parameters = new List<object?> { module, model, id };
        var list = string.Concat(starts.Select((s, i) => { parameters.Add(s); return (i == 0 ? " OR [transition] IN (" : ", ") + "@p" + (i + 3).ToString(CultureInfo.InvariantCulture); }))
            + (starts.Count > 0 ? ")" : "");
        try
        {
            var rows = await RecordDb.RowsAsync(db, StartRowsSelect.Replace("{0}", list, StringComparison.Ordinal), parameters, ["transition", "employee", "legacy"], ct);
            return Initiator(flow, rows);
        }
        catch (SqlException e) when (NotMadeYet(e.Number)) { return null; }
    }

    /// <summary>The parties of a step on record <paramref name="id"/> by <paramref name="userName"/>.</summary>
    public static async Task<FlowParties> PartiesAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, string? userName, CancellationToken ct)
        => new(await EmployeeOfAsync(db, userName, ct), await InitiatorAsync(db, flow, type, id, ct));
}
