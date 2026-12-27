using System.Globalization;
using PEMS.Persistence.Context;
using PEMS.Domain.Entities;

namespace PEMS.Web.Definitions;

/// <summary>
/// a running record that stands on a stage an administrator added to the old workflow, which the flow of the definition does not have. It goes on from the
/// known stage it came from (the newest one its history left), or from the first known stage of its version, and is named in the start log, so the added stage
/// can be added to the flow in the definition editor.
/// </summary>
public static class LegacyStages
{
    /// <summary>The key of that stage; null when the current stage is known (<paramref name="known"/>: stage id to its key) or the version has no known
    /// stage.</summary>
    public static string? Before(WorkflowInstance instance, IReadOnlyDictionary<int, string> known, IEnumerable<WorkflowHistory> history,
        IEnumerable<WorkflowStage> stages)
        => instance is not { Status: "Running", CurrentStageId: { } current } || known.ContainsKey(current) ? null
            : history.Where(h => h.WorkflowInstanceId == instance.WorkflowInstanceId).OrderByDescending(h => h.WorkflowHistoryId).Select(h => h.FromStageId)
                .Concat(stages.Where(s => s.WorkflowVersionId == instance.WorkflowVersionId).OrderBy(s => s.StageOrder).Select(s => (int?)s.WorkflowStageId))
                .Select(id => known.GetValueOrDefault(id ?? 0)).FirstOrDefault(key => key is not null);

    /// <summary>The line of the start log.</summary>
    public static string Line(int record, WorkflowInstance instance, IEnumerable<WorkflowStage> stages, string before)
        => $"record {record}: the stage '{stages.FirstOrDefault(s => s.WorkflowStageId == instance.CurrentStageId)?.Name}' was added on the administration "
            + $"page and is not in the flow; the record goes on from '{before}'. Add the stage to the flow in the definition editor to use it again.";

    /// <summary>
    /// The record <paramref name="id"/> enters <paramref name="status"/> as a move does (its task, its people, a step that is not needed is skipped), with
    /// <paramref name="also"/> as one more person who may take it. A refusal (nobody can take the step) undoes only this entry.
    /// </summary>
    public static async Task<ActionOutcome?> EnterAsync(IServiceProvider services, PEMSDbContext db, RecordType type, ModelFlow flow, int id, string status,
        int? initiator, int? also, CancellationToken ct)
    {
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row) return null;
        row["id"] = id;
        var transaction = db.Database.CurrentTransaction!;
        var savepoint = "entry" + id.ToString(CultureInfo.InvariantCulture);
        await transaction.CreateSavepointAsync(savepoint, ct);
        var refused = await ModelFlows.EnterAsync(services, db, flow, type, row, null, status, initiator,
            new ActionInvocation(new Dictionary<string, string?>(), "en", [], "system"), ct, also: also);
        if (refused is not null) await transaction.RollbackToSavepointAsync(savepoint, ct);
        return refused;
    }
}
