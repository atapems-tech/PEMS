using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Domain.Entities;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1303 (C2): the cut-over of the approvals of one flow (see <see cref="ModelFlowCutover"/>); the caller runs it in one transaction.</summary>
public sealed class ModelFlowCutoverRun(PEMSDbContext db, RecordType type, ModelFlow flow, CutoverLegacy legacy, ICutoverTarget target)
{
    private readonly CutoverReport _report = new(type.FlowKey);
    private readonly RecordField _field = ModelFlow.StatusField(type)!;
    private List<WorkflowStage> _stages = [];
    private List<WorkflowHistory> _history = [];
    private IReadOnlyDictionary<int, string> _statuses = new Dictionary<int, string>();
    private IReadOnlyDictionary<int, string> _userNames = new Dictionary<int, string>();
    private ILookup<int, WorkflowInstanceStage> _lines = Array.Empty<WorkflowInstanceStage>().ToLookup(s => 0);

    public async Task<CutoverReport> RunAsync(CancellationToken ct)
    {
        if (await target.DoneAsync(ct)) { _report.AlreadyDone = true; return _report; }
        var byRecord = (await ReadAsync(ct)).ToLookup(i => i.BusinessObjectId);
        var map = ModelFlowCutover.StoredMap(_statuses, _stages, legacy);
        foreach (var row in await target.RecordsAsync(ct))
        {
            if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } id) continue;
            var mine = byRecord[id].OrderByDescending(i => i.StartDate).ThenByDescending(i => i.WorkflowInstanceId).ToList();
            if (legacy.Follows is { } follows && await FollowAsync(follows, row, id, mine, ct)) { _report.Records++; continue; }
            if (mine.Count == 0 && (type.Beside is not null || legacy.KeepsStatus)) continue;   // SCRUM-1399: a flow beside the record that never ran
            _report.Records++;
            if (legacy.KeepsStatus) await HistoryOnlyAsync(row, id, mine, ct);
            else await RecordAsync(row, id, mine, map, ct);
        }
        await db.SaveChangesAsync(ct);
        await target.LedgerAsync(_report, ct);
        return _report;
    }

    /// <summary>The old instances of the flow, with their stages, lines, history and the users they name. The old tables are read and closed through EF.</summary>
    private async Task<List<WorkflowInstance>> ReadAsync(CancellationToken ct)
    {
        var instances = await db.WorkflowInstances.Where(i => legacy.ObjectTypes.Contains(i.BusinessObjectType)).ToListAsync(ct);
        var used = instances.Select(i => i.WorkflowVersionId).Distinct().ToList();
        var versions = legacy.Workflow is { } old
            ? await db.WorkflowVersions.Where(v => v.Definition!.Module == old.Module && v.Definition.Category == old.Context).Select(v => v.WorkflowVersionId).ToListAsync(ct) : used;
        instances = instances.Where(i => versions.Contains(i.WorkflowVersionId)).ToList();
        _stages = await db.WorkflowStages.Where(s => versions.Contains(s.WorkflowVersionId)).ToListAsync(ct);
        _statuses = ModelFlowCutover.Statuses(flow, legacy, _stages);
        var ids = instances.Select(i => i.WorkflowInstanceId).ToList();
        _history = await db.WorkflowHistories.Where(h => ids.Contains(h.WorkflowInstanceId)).ToListAsync(ct);
        var running = instances.Where(i => i.Status == "Running").Select(i => i.WorkflowInstanceId).ToList();
        _lines = (await db.WorkflowInstanceStages.Include(s => s.Candidates).Where(s => running.Contains(s.WorkflowInstanceId)).ToListAsync(ct)).ToLookup(s => s.WorkflowInstanceId);
        var employees = _history.Select(h => h.UserId).Concat(instances.Select(i => i.InitiatedById)).OfType<int>().Distinct().ToList();
        _userNames = (await db.Users.Where(u => u.EmployeeId != null && employees.Contains(u.EmployeeId.Value)).Select(u => new { u.EmployeeId, u.UserName }).ToListAsync(ct))
            .GroupBy(u => u.EmployeeId!.Value).ToDictionary(g => g.Key, g => g.First().UserName ?? "");
        return instances;
    }

    /// <summary>One record with its instances <paramref name="mine"/>, the newest first: its status, the history of them all, and the open task of the running one.</summary>
    private async Task RecordAsync(Dictionary<string, object?> row, int id, List<WorkflowInstance> mine, IReadOnlyDictionary<string, string> map, CancellationToken ct)
    {
        var newest = mine.FirstOrDefault();
        var stored = row.GetValueOrDefault(_field.Name);
        var before = newest is null ? null : LegacyStages.Before(newest, _statuses, _history, _stages);   // SCRUM-1386
        if ((before ?? ModelFlowCutover.StatusOf(newest, _statuses, stored, map, legacy, flow)) is not { } status)
        {
            _report.Unknown.Add(newest is null ? $"record {id}: the stored status '{stored}'" : $"record {id}: instance {newest.WorkflowInstanceId} ({newest.Status})");
            return;
        }
        if (newest is null && stored is null && flow.Status(status) is { Responsible: true }) { await StartAsync(row, id, status, ct); return; }
        if (type.Beside is null && !Equals(stored, status)) { await target.SetStatusAsync(id, status, ct); _report.Changed++; }

        await HistoryAsync(id, mine, ct);
        foreach (var instance in mine.Where(i => i.Status == "Running"))
        {
            var open = _lines[instance.WorkflowInstanceId].Where(s => s.Status == "Pending").ToList();
            if (instance == newest && before is null && open.Count > 0) await CarryTaskAsync(id, status, instance, open, ct);
            Close(instance, open);
        }
        if (before is not null) await GoOnAsync(row, id, status, newest!, ct);
        else if (type.Beside is not null && newest is { Status: not "Migrated" }) await target.OpenTaskAsync(id, status, Utc(newest.CompletionDate ?? newest.StartDate), null, null, ct);   // the end of the run
    }

    /// <summary>The history of the instances of one record, in the order it was written.</summary>
    private async Task HistoryAsync(int id, List<WorkflowInstance> mine, CancellationToken ct)
    {
        var byInstance = _history.ToLookup(h => h.WorkflowInstanceId);
        foreach (var (h, instance) in mine.SelectMany(i => byInstance[i.WorkflowInstanceId], (i, h) => (h, i)).OrderBy(x => x.h.ActionDate).ThenBy(x => x.h.WorkflowHistoryId))
        {
            var carried = ModelFlowCutover.HistoryRow(h, instance, _statuses, legacy, flow, _userNames);
            await target.AddHistoryAsync(id, carried, ct);
            _report.History++;
            if (carried.CreatedBy is null) _report.HistoryWithoutUser++;
        }
    }

    /// <summary>
    /// SCRUM-1399 (<see cref="CutoverLegacy.KeepsStatus"/>): the history of the runs, and for one that is still open a last row that says where it goes on. The record waits at its own status as
    /// before; the task My Work lists it by is opened when it has none (it entered that status before the flow engine), and nobody is told again.
    /// </summary>
    private async Task HistoryOnlyAsync(Dictionary<string, object?> row, int id, List<WorkflowInstance> mine, CancellationToken ct)
    {
        await HistoryAsync(id, mine, ct);
        var running = mine.Where(i => i.Status == "Running").ToList();
        if (running.Count == 0) return;
        var status = flow.Current(row.GetValueOrDefault(_field.Name));
        await target.AddHistoryAsync(id, new CutoverHistoryRow(null, status, status, null, null, null, DateTime.UtcNow, null, true, "Migrate"), ct);
        if (flow.Status(status) is { Final: false } && !await target.HasTaskAsync(id, ct))
        {
            await target.OpenTaskAsync(id, status!, Utc(running[0].StartDate), null, null, ct);
            _report.Tasks++;
        }
        foreach (var instance in running) Close(instance, _lines[instance.WorkflowInstanceId].Where(s => s.Status == "Pending").ToList());
    }

    /// <summary>
    /// SCRUM-1399 (<see cref="CutoverFollows"/>): the approval of a record that runs, by its review rows, whatever its old run says; for any other record a run that is still open ends. False when the
    /// old run says it as well: it never ran, it ended, or it is past the vote as the record is.
    /// </summary>
    private async Task<bool> FollowAsync(CutoverFollows follows, Dictionary<string, object?> row, int id, List<WorkflowInstance> mine, CancellationToken ct)
    {
        var running = mine.Where(i => i.Status == "Running").ToList();
        var runs = follows.Runs(row);
        if (!runs && running.Count == 0) return false;
        var first = flow.Initial!.Slug;
        var votes = runs ? follows.Votes(await target.ReviewsAsync(follows.RecordType, follows.Match, id, ct)) : [];
        var decided = runs ? CutoverFollows.Decided(flow, votes) : null;
        if (decided is not null && running.Count > 0 && _statuses.GetValueOrDefault(running[0].CurrentStageId ?? 0) != first) return false;

        await HistoryAsync(id, mine, ct);
        if (running.Count == 0) { await RowAsync(null, null, first, "Start"); _report.Started++; }
        if (decided is not null) await RowAsync(decided.Slug, first, decided.To, decided.Action ?? "");
        if (!runs) await RowAsync(null, _statuses.GetValueOrDefault(running[0].CurrentStageId ?? 0), legacy.Cancelled!, "Cancel");
        var status = runs ? decided?.To ?? first : legacy.Cancelled!;
        var task = await target.OpenTaskAsync(id, status, running.Count > 0 ? Utc(running[0].StartDate) : DateTime.UtcNow, null, null, ct);
        if (status == first) foreach (var vote in votes) await target.AddVoteAsync(task, id, status, vote, ct);
        if (runs) _report.Tasks++;
        foreach (var instance in running) Close(instance, _lines[instance.WorkflowInstanceId].Where(s => s.Status == "Pending").ToList());
        return true;

        Task RowAsync(string? step, string? from, string to, string action)
            => target.AddHistoryAsync(id, new CutoverHistoryRow(step, from, to, null, null, null, DateTime.UtcNow, null, action != "Start", action), ct);
    }

    /// <summary>Ruling 1: a never-started record whose initial status is responsible starts as record.create starts it, by its creator.</summary>
    private async Task StartAsync(Dictionary<string, object?> row, int id, string status, CancellationToken ct)
    {
        var creator = row.GetValueOrDefault(RecordSql.SystemName(type, "createdBy")) as string;
        if (await ModelFlowActors.EmployeeOfAsync(db, creator, ct) is null)
        {
            _report.Unknown.Add($"record {id}: its creator '{creator}' has no employee to start the flow");
            return;
        }
        row[_field.Name] = status;
        if (await target.StartAsync(row, creator!, ct) is not null) { _report.Unknown.Add($"record {id}: the start into '{status}' was refused"); return; }
        await target.SetStatusAsync(id, status, ct);
        _report.Started++;
        _report.Changed++;
    }

    /// <summary>The open stages of a running instance as the open task of its record, with the candidates and the votes as they are, never resolved again.</summary>
    private async Task CarryTaskAsync(int id, string status, WorkflowInstance instance, List<WorkflowInstanceStage> open, CancellationToken ct)
    {
        var current = open.FirstOrDefault(s => s.WorkflowStageId == instance.CurrentStageId) ?? open[0];
        var task = await target.OpenTaskAsync(id, status, Utc(open.Min(s => s.AssignedDate)), current.ResolutionState, current.ResolutionDetails, ct);
        foreach (var c in open.SelectMany(s => s.Candidates).OrderBy(c => c.WorkflowInstanceStageCandidateId))
            await target.AddCandidateAsync(task, new FlowCandidate(c.EmployeeId, c.IsSelected, c.Reason), ct);
        if (flow.Status(status)?.Vote is not null)
            foreach (var vote in EntityFlowCutover.Votes(_lines[instance.WorkflowInstanceId].Where(s => s.WorkflowStageId == instance.CurrentStageId).OrderBy(s => s.WorkflowInstanceStageId)
                .Select(s => new OldLine(s.AssignedToRole, s.AssignedToEmployeeId, s.Status, s.Decision, s.ActionDate))))
                await target.AddVoteAsync(task, id, status, vote, ct);
        _report.Tasks++;
    }

    /// <summary>SCRUM-1386: the record goes on from <paramref name="status"/>, the stage before the one the flow does not have. The people of a status they are given at are not known again.</summary>
    private async Task GoOnAsync(Dictionary<string, object?> row, int id, string status, WorkflowInstance instance, CancellationToken ct)
    {
        _report.Added.Add(LegacyStages.Line(id, instance, _stages, status));
        row[_field.Name] = status;
        if (flow.Status(status)?.Vote is { Given: true } || await target.EnterAsync(row, status, instance.InitiatedById, ct) is not null) _report.Unknown.Add($"record {id}: nobody can take the step '{status}'");
    }

    /// <summary>Marks a running instance and its open stages as migrated, with a history row that says so.</summary>
    private void Close(WorkflowInstance instance, List<WorkflowInstanceStage> open)
    {
        foreach (var s in open) s.Status = "Migrated";
        db.WorkflowHistories.Add(new WorkflowHistory
        {
            WorkflowInstanceId = instance.WorkflowInstanceId, FromStageId = instance.CurrentStageId, ToStageId = null, ActionType = "Migrate", Decision = "Migrate",
            Comment = "cut over to the model flow " + flow.ModelKey, ActionDate = DateTime.Now,
        });
        instance.Status = "Migrated";
        _report.Closed++;
    }

    private static DateTime Utc(DateTime local) => DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
}

/// <summary>SCRUM-1303 (C2): the cut-over's writes to the model, its history, the task tables and the ledger.</summary>
public sealed class SqlCutoverTarget(IServiceProvider services, PEMSDbContext db, RecordType type, ModelFlow flow) : ICutoverTarget
{
    private const string LedgerSelect = "SELECT COUNT(*) FROM [admin].[schema-ledger] WHERE [module] = @p0 AND [model] = @p1 AND [change] = @p2;";

    private const string HistoryInsert = """
        INSERT INTO [admin].[workflow-history] ([module], [model], [record], [transition], [from-status], [to-status], [comment], [role], [created-by], [created-at], [employee], [legacy], [action])
        VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12);
        """;

    private const string TaskInsert = """
        INSERT INTO [admin].[workflow-task] ([module], [model], [record], [status], [entered-at], [state], [details], [created-by]) OUTPUT INSERTED.[id] VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7);
        """;

    private const string Actor = "system";

    private string Module => RecordSql.IsModelKey(type.FlowKey, out var module, out _) ? module : "";
    private string Model => RecordSql.IsModelKey(type.FlowKey, out _, out var model) ? model : "";

    public async Task<bool> DoneAsync(CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db, LedgerSelect, [Module, Model, ModelFlowCutover.LedgerChange], ct), CultureInfo.InvariantCulture) > 0;

    public async Task<IReadOnlyList<Dictionary<string, object?>>> RecordsAsync(CancellationToken ct)
    {
        var names = RecordFields.All(type);
        return await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)} ORDER BY {RecordSql.Sys(type, "id")};", [], names, ct);
    }

    public Task SetStatusAsync(int id, string status, CancellationToken ct)
    {
        var (column, stored) = ModelAdoptions.WriteColumn(type, ModelFlow.StatusField(type)!.Name, status);   // SCRUM-1323 (G-WA): as the table stores it
        return RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {column} = @p0 WHERE {RecordSql.Sys(type, "id")} = @p1;", [stored, id], ct);
    }

    public Task AddHistoryAsync(int id, CutoverHistoryRow r, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, HistoryInsert, [Module, Model, id, r.Transition, r.From, r.To, r.Comment, r.Role, r.CreatedBy, r.CreatedAtUtc, r.Employee, r.Legacy, r.Action], ct);

    public async Task<int> OpenTaskAsync(int id, string status, DateTime enteredAtUtc, string? state, string? details, CancellationToken ct)
        => ModelFlowActors.Employee(await RecordDb.ScalarAsync(db, TaskInsert, [Module, Model, id, status, enteredAtUtc, state, details, Actor], ct))!.Value;

    public async Task<IReadOnlyList<Dictionary<string, object?>>> ReviewsAsync(string recordType, string match, int id, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct) is not { } reviews) throw new InvalidOperationException($"legacy.follows names the unknown model {recordType}.");
        var names = RecordFields.All(reviews);
        return await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(reviews, n)))} FROM {RecordSql.Quoted(reviews.Key)} WHERE {RecordSql.Column(reviews, match)} = @p0;", [id], names, ct);
    }

    public async Task<bool> HasTaskAsync(int id, CancellationToken ct) => await ModelFlowActors.OpenTaskAsync(db, type, id, ct) is not null;

    public Task AddCandidateAsync(int task, FlowCandidate candidate, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [task, candidate.Employee, candidate.Selected, candidate.Reason, Actor], ct);

    public Task AddVoteAsync(int task, int id, string status, CarriedVote vote, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, EntityFlowCutoverRun.VoteCarry, [task, Module, Model, id, status, vote.Participant, vote.Decision, vote.When, Actor], ct);

    public Task<ActionOutcome?> StartAsync(Dictionary<string, object?> row, string userName, CancellationToken ct)
        => OrUndoneAsync(row, userName, call => ModelFlows.StartedAsync(services, db, flow, type, row, call, ct), ct);

    public Task<ActionOutcome?> EnterAsync(Dictionary<string, object?> row, string status, int? initiator, CancellationToken ct)
        => OrUndoneAsync(row, Actor, call => ModelFlows.EnterAsync(services, db, flow, type, row, null, status, initiator, call, ct), ct);

    /// <summary>Runs <paramref name="step"/> for one record; a refusal undoes what it wrote and nothing else.</summary>
    private async Task<ActionOutcome?> OrUndoneAsync(Dictionary<string, object?> row, string userName, Func<ActionInvocation, Task<ActionOutcome?>> step, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction!;
        var savepoint = "cutover" + Convert.ToString(row["id"], CultureInfo.InvariantCulture);
        await transaction.CreateSavepointAsync(savepoint, ct);
        var refused = await step(new ActionInvocation(new Dictionary<string, string?>(), "en", [], userName));
        if (refused is not null) await transaction.RollbackToSavepointAsync(savepoint, ct);
        return refused;
    }

    public Task LedgerAsync(CutoverReport report, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, ModelSql.Ledger, [Module, Model, 0, ModelFlowCutover.LedgerChange, flow.ModelKey, report.Summary(), report.Complete ? "applied" : "failed",
            report.Complete ? null : string.Join("; ", report.Unknown), Actor, null], ct);
}

/// <summary>
/// SCRUM-1303 (C2): the start step: once per published flow with a <c>legacy</c> block (not an EF entity block), after the start appliers (the schema applier's legacy move) ran: what the installation
/// changed in the old workflow goes into the flow (<see cref="LegacyFlowChanges"/>), then the cut-over in one transaction. A flow whose run fails is logged and left for the next start; the others go on.
/// </summary>
public sealed class ModelFlowCutoverStep(IServiceScopeFactory scopes, ILogger<ModelFlowCutoverStep> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PEMSDbContext>();
        // SCRUM-1359: under the start lock, so two instances that start together never both carry a model over
        await using var startLock = await PEMS.Persistence.Initialization.StartLock.AcquireAsync(db, services.GetService<PEMS.Persistence.Initialization.StartLockOptions>(), logger, cancellationToken);
        foreach (var published in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Workflow, "core", cancellationToken))
        {
            if (ModelFlow.Parse(published.Key, published.PayloadJson) is null)
                logger.LogWarning("The workflow {Flow} is of the engine before the flows and runs no more; draw it again as a flow in the workflow designer.", published.Key);
            if (CutoverLegacy.Of(JsonNode.Parse(published.PayloadJson)) is not { } legacy) continue;
            try { await RunAsync(services, db, published, legacy, cancellationToken); }
            catch (Exception e) when (e is DbException or DbUpdateException or InvalidOperationException)
            {
                db.ChangeTracker.Clear();
                logger.LogError(e, "The cut-over of {Flow} failed and was undone; it runs again at the next start.", published.Key);
            }
        }
        foreach (var left in await db.WorkflowInstances.Where(i => i.Status == "Running").GroupBy(i => i.BusinessObjectType).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken))
            logger.LogWarning("{Count} approvals of {Type} run in the old workflow tables and no flow takes them; they stay readable there.", left.Count, left.Key);
    }

    private async Task RunAsync(IServiceProvider services, PEMSDbContext db, PublishedDefinition published, CutoverLegacy legacy, CancellationToken ct)
    {
        var type = await FlowPlace.TypeAsync(services.GetRequiredService<RecordTypeRegistry>(), published.Key, published.PayloadJson, ct);
        if (type is null || ModelFlow.Parse(published.Key, published.PayloadJson) is not { } flow || ModelFlow.StatusField(type) is null || (type.Adopt is not null && ModelAdoptions.TableOf(type.Key) is null))
        {
            logger.LogWarning("The cut-over of {Flow} waits: its record type, flow, status field or table is not there.", published.Key);
            return;
        }
        if (await new SqlCutoverTarget(services, db, type, flow).DoneAsync(ct)) return;
        if (await LegacyFlowChanges.PublishAsync(services, db, published, legacy, logger, ct) is { } changed) (flow, legacy) = changed;
        var report = await RecordTransaction.RunAsync(db, () => new ModelFlowCutoverRun(db, type, flow, legacy, new SqlCutoverTarget(services, db, type, flow)).RunAsync(ct), _ => true, ct);
        logger.Log(report.Complete && report.Added.Count == 0 ? LogLevel.Information : LogLevel.Warning, "Cut-over {Summary}. Unknown: {Unknown}", report.Summary(),
            string.Join("; ", report.Unknown.Concat(report.Added)));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
