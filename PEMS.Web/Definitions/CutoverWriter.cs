using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>What a cut-over writes for the model <paramref name="modelKey"/>, in the name of <paramref name="actor"/>: one place for the cut-over of an entity
/// and that of a record workflow.</summary>
public class CutoverWriter(PEMSDbContext db, RecordModel type, string modelKey, string actor)
{
    private const string LedgerSelect = "SELECT COUNT(*) FROM [admin].[schema-ledger] WHERE [module] = @p0 AND [model] = @p1 AND [change] = @p2;";

    private const string HistoryInsert = """
        INSERT INTO [admin].[workflow-history] ([module], [model], [record], [transition], [from-status], [to-status], [comment], [role],
        [created-by], [employee], [legacy], [action], [created-at])
        VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12);
        """;

    private const string TaskInsert = """
        INSERT INTO [admin].[workflow-task] ([module], [model], [record], [status], [entered-at], [state], [details], [created-by]) OUTPUT INSERTED.[id]
        VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7);
        """;

    private const string VoteInsert = """
        INSERT INTO [admin].[workflow-vote] ([task], [module], [model], [record], [status], [participant], [decision], [when], [created-by])
        VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8);
        """;

    protected PEMSDbContext Db => db;
    protected RecordModel Type => type;

    public string Module => RecordSql.IsModelKey(modelKey, out var module, out _) ? module : "";
    public string Model => RecordSql.IsModelKey(modelKey, out _, out var model) ? model : "";

    /// <summary>Whether the ledger holds <paramref name="change"/> for the model: the cut-over ran.</summary>
    public async Task<bool> DoneAsync(string change, CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db, LedgerSelect, [Module, Model, change], ct), CultureInfo.InvariantCulture) > 0;

    public Task SetStatusAsync(int id, string status, CancellationToken ct)
    {
        var (column, stored) = ModelAdoptions.WriteColumn(type, ModelFlow.StatusField(type)!.Name, status);   // as the table stores it
        return RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {column} = @p0 WHERE {RecordSql.Column(type, "id")} = @p1;",
            [stored, id], ct);
    }

    /// <summary>A comment and an old action longer than their columns are cut.</summary>
    public Task AddHistoryAsync(int id, CutoverHistoryRow h, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, HistoryInsert, [Module, Model, id, h.Transition, h.From, h.To, Cut(h.Comment, ModelFlows.MaxComment), h.Role,
            h.CreatedBy, h.Employee, h.Legacy, Cut(h.Action, 60), h.CreatedAtUtc], ct);

    private static string? Cut(string? text, int max) => text is { } t && t.Length > max ? t[..max] : text;

    public async Task<int> OpenTaskAsync(int id, string status, DateTime enteredAt, string? state, string? details, CancellationToken ct)
        => ModelFlowActors.Employee(await RecordDb.ScalarAsync(db, TaskInsert, [Module, Model, id, status, enteredAt, state, details, actor], ct))!.Value;

    public Task AddCandidateAsync(int task, FlowCandidate candidate, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [task, candidate.Employee, candidate.Selected, candidate.Reason, actor], ct);

    public Task AddVoteAsync(int task, int id, string status, CarriedVote vote, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, VoteInsert, [task, Module, Model, id, status, vote.Participant, vote.Decision, vote.When, actor], ct);

    /// <summary>One step of the engine for one record inside the cut-over; what it refuses undoes only this step.</summary>
    public static async Task<ActionOutcome?> OrUndoneAsync(PEMSDbContext db, object? id, string userName, Func<ActionInvocation, Task<ActionOutcome?>> step,
        CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction!;
        var savepoint = "cutover" + Convert.ToString(id, CultureInfo.InvariantCulture);
        await transaction.CreateSavepointAsync(savepoint, ct);
        var refused = await step(new ActionInvocation(new Dictionary<string, string?>(), "en", [], userName));
        if (refused is not null) await transaction.RollbackToSavepointAsync(savepoint, ct);
        return refused;
    }

    /// <summary>Marks a running instance and its open stages as migrated, with a history row that says so.</summary>
    public static void Close(PEMSDbContext db, ModelFlow flow, WorkflowInstance instance, IEnumerable<WorkflowInstanceStage> open)
    {
        foreach (var stage in open) stage.Status = "Migrated";
        db.WorkflowHistories.Add(new WorkflowHistory
        {
            WorkflowInstanceId = instance.WorkflowInstanceId, FromStageId = instance.CurrentStageId, ToStageId = null, ActionType = "Migrate",
                Decision = "Migrate",
            Comment = "cut over to the model flow " + flow.ModelKey, ActionDate = Clock.Now,
        });
        instance.Status = "Migrated";
    }
}
