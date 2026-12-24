using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.WorkflowPlatform.Entities;

namespace PEMS.Web.Definitions;

// SCRUM-1303 (redesign C2): the cut-over of a record workflow (WorkflowPlatform) to the model flow of a converted model. The flow's `legacy` block names the old workflow, the record type its
// instances were bound to, the status of each old stage key and the four ends:
//   "legacy": { "workflow": "<old workflow key>", "recordType": "<old record type>", "stages": { "<stage key>": "<status>" }, "completed": "..", "rejected": "..", "returned": "..", "cancelled": ".." }
// A block with `entity` is an EF entity flow (E2 IC1), cut over by its own check and step: both here skip it.
// Each record's new status is decided by its newest instance first (running: its stage; else the instance's end), then by the stored value (Map 1: business status, stage name cut to 100 or
// stage key of every version's stage rows), and a never-started record gets the initial status (ruling 1: on a responsible initial status it is started as record.create starts it). Anything no
// map knows is reported and left unchanged, and the cut-over is marked incomplete. The history of every instance is carried over (Map 2; ruling 2: only an old Start row is a start row, every
// other row keeps its old action and is marked legacy); a running instance's open stage becomes an open task with its candidate snapshot unchanged, then the instance and its pending stages are
// Migrated (a Migrate row), so MyWork drops them. One run per model, all in one transaction, recorded in [admin].[schema-ledger] (change flow-cut-over), so a second start changes nothing.

/// <summary>SCRUM-1303 (C2): the <c>legacy</c> block of a model flow cut over from a record workflow.</summary>
public sealed record CutoverLegacy(string Workflow, string RecordType, IReadOnlyDictionary<string, string> Stages, string? Completed, string? Rejected, string? Returned, string? Cancelled)
{
    /// <summary>The block of a flow root: null when there is none, or for a block with <c>entity</c> (an EF entity flow, E2 IC1, left to its own cut-over).</summary>
    public static CutoverLegacy? Of(JsonNode? root)
    {
        if (root?["legacy"] is not JsonObject legacy || legacy.ContainsKey("entity")) return null;
        var stages = (legacy["stages"] as JsonObject ?? new JsonObject()).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal);
        return new(EntityJson.Str(legacy["workflow"]) ?? "", EntityJson.Str(legacy["recordType"]) ?? "", stages, EntityJson.Str(legacy["completed"]), EntityJson.Str(legacy["rejected"]),
            EntityJson.Str(legacy["returned"]), EntityJson.Str(legacy["cancelled"]));
    }

    /// <summary>A flow root whose block is an EF entity flow's (E2 IC1).</summary>
    public static bool IsEntityBlock(JsonNode? root) => root?["legacy"] is JsonObject legacy && legacy.ContainsKey("entity");
}

/// <summary>One history row as the model history keeps it (Map 2).</summary>
public sealed record CutoverHistoryRow(string? Transition, string? From, string? To, string? Comment, string? Role, string? CreatedBy, DateTime CreatedAtUtc, int? Employee, bool Legacy, string Action);

/// <summary>What one model's cut-over did, and what it could not map (then it is incomplete).</summary>
public sealed class CutoverReport(string model)
{
    public string Model { get; } = model;
    public bool AlreadyDone { get; set; }
    public int Records { get; set; }
    public int Changed { get; set; }
    public int Started { get; set; }
    public int History { get; set; }
    public int HistoryWithoutUser { get; set; }
    public int Tasks { get; set; }
    public int Closed { get; set; }
    public List<string> Unknown { get; } = [];
    /// <summary>SCRUM-1386: the running records that stood on a stage an administrator added (<see cref="LegacyStages"/>).</summary>
    public List<string> Added { get; } = [];
    public bool Complete => Unknown.Count == 0;

    public string Summary() => string.Create(CultureInfo.InvariantCulture,
        $"{Model}: {Records} records, {Changed} statuses written, {Started} started, {History} history rows ({HistoryWithoutUser} without a user), {Tasks} open tasks, {Closed} instances migrated, {Unknown.Count} unknown");
}

/// <summary>SCRUM-1303 (C2): what the cut-over writes on the model side, so that <see cref="ModelFlowCutover.RunAsync"/> is tested over a fake (the old tables are read through EF).</summary>
public interface ICutoverTarget
{
    /// <summary>Whether this model's cut-over already ran (its ledger row).</summary>
    Task<bool> DoneAsync(CancellationToken ct);

    /// <summary>Every row of the model, as name to value.</summary>
    Task<IReadOnlyList<Dictionary<string, object?>>> RecordsAsync(CancellationToken ct);

    Task SetStatusAsync(int id, string status, CancellationToken ct);

    Task AddHistoryAsync(int id, CutoverHistoryRow row, CancellationToken ct);

    /// <summary>Opens the task of the record's status, with the old stage's resolution state and details; returns its id.</summary>
    Task<int> OpenTaskAsync(int id, string status, DateTime enteredAtUtc, string? state, string? details, CancellationToken ct);

    Task AddCandidateAsync(int task, FlowCandidate candidate, CancellationToken ct);

    /// <summary>Ruling 1: starts a never-started record as record.create does (start row, entry into the initial status) by <paramref name="userName"/>; a refusal undoes only this record.</summary>
    Task<ActionOutcome?> StartAsync(Dictionary<string, object?> row, string userName, CancellationToken ct);

    /// <summary>SCRUM-1386: a running record enters <paramref name="status"/> as a move does: its task and the people who may take it; a refusal (nobody can take it) undoes only this entry.</summary>
    Task<ActionOutcome?> EnterAsync(Dictionary<string, object?> row, string status, int? initiator, CancellationToken ct);

    Task LedgerAsync(CutoverReport report, CancellationToken ct);
}

/// <summary>SCRUM-1303 (C2): the cut-over of a record workflow to a model flow (see the file comment). The maps are pure.</summary>
public static class ModelFlowCutover
{
    public const string LedgerChange = "flow-cut-over";
    public const int StoredMaxLength = 100;

    /// <summary>The shipped stage key of a stage row: its business status when that is a key, else the key of the shipped stage with its name (as the shipper matches stages); null for none.</summary>
    public static string? KeyOf(ShippedWorkflow old, WorkflowStage row)
        => old.Stages.FirstOrDefault(s => s.Key == row.BusinessStatus)?.Key ?? old.Stages.FirstOrDefault(s => s.Name == row.Name)?.Key;

    /// <summary>Map 1: a stored status value (the business status, the stage name cut to 100, the stage key of a stage row of any version; completed; rejected) to its status slug.</summary>
    public static IReadOnlyDictionary<string, string> StoredMap(ShippedWorkflow old, IEnumerable<WorkflowStage> rows, CutoverLegacy legacy)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (KeyOf(old, row) is not { } key || !legacy.Stages.TryGetValue(key, out var slug)) continue;
            if (row.BusinessStatus is { Length: > 0 } business) map.TryAdd(business, slug);
            map.TryAdd(row.Name.Length > StoredMaxLength ? row.Name[..StoredMaxLength] : row.Name, slug);
            map.TryAdd(key, slug);
        }
        if (legacy.Completed is { } completed) map.TryAdd("completed", completed);
        if (legacy.Rejected is { } rejected) map.TryAdd("rejected", rejected);
        return map;
    }

    /// <summary>
    /// The new status of a record: by its newest instance (running: its current stage; completed, rejected, returned, cancelled: that end), else by its stored value (Map 1), else (never
    /// started, nothing stored) the flow's initial status. Null when no map knows it.
    /// </summary>
    public static string? StatusOf(WorkflowInstance? newest, IReadOnlyDictionary<int, string> stageKeys, object? stored, IReadOnlyDictionary<string, string> map, CutoverLegacy legacy, ModelFlow flow)
    {
        if (newest is null) return stored is string { Length: > 0 } value ? map.GetValueOrDefault(value) : flow.Initial?.Slug;
        return newest.Status switch
        {
            "Running" => newest.CurrentStageId is { } stage && stageKeys.TryGetValue(stage, out var key) ? legacy.Stages.GetValueOrDefault(key) : null,
            "Completed" => legacy.Completed,
            "Rejected" => legacy.Rejected,
            "Returned" => legacy.Returned,
            "Cancelled" => legacy.Cancelled,
            _ => null,
        };
    }

    /// <summary>
    /// Map 2: one old history row as a model history row. From and to are the statuses of the stages (an instance's end by the action when there is no next stage); the transition is the
    /// flow's only one between them, else none (a row of an instance is a step of a started record, so a transition of the legacy lifecycle is not asked: SCRUM-1350). Ruling 2: only a Start row is a start row (no transition, the instance's initiator as its employee); every other row keeps its old action and is
    /// marked legacy. The employee's user name is the row's author; the local action date is stored as UTC.
    /// </summary>
    public static CutoverHistoryRow HistoryRow(WorkflowHistory h, WorkflowInstance instance, IReadOnlyDictionary<int, string> stageKeys, CutoverLegacy legacy, ModelFlow flow,
        IReadOnlyDictionary<int, string> userNames)
    {
        string? Status(int? stage) => stage is { } id && stageKeys.TryGetValue(id, out var key) ? legacy.Stages.GetValueOrDefault(key) : null;
        var start = h.ActionType == "Start";
        var from = Status(h.FromStageId);
        var to = h.ToStageId is not null ? Status(h.ToStageId) : h.ActionType switch
        {
            "Reject" => legacy.Rejected,
            "Return" => legacy.Returned,
            "Cancel" => legacy.Cancelled,
            _ => legacy.Completed,
        };
        var between = start || from is null || to is null ? new List<FlowTransition>() : flow.Transitions
            .Where(t => ModelFlowActors.OfLifecycle(t.Lifecycle, started: true) && t.From.Contains(from, StringComparer.Ordinal) && t.To == to).ToList();
        var employee = start ? instance.InitiatedById : h.UserId;
        return new CutoverHistoryRow(between.Count == 1 ? between[0].Slug : null, from, to, h.ActionType == "AutoSkip" ? "auto-skip: " + h.Comment : h.Comment, h.Role,
            employee is { } e ? userNames.GetValueOrDefault(e) : null, DateTime.SpecifyKind(h.ActionDate, DateTimeKind.Local).ToUniversalTime(), employee, !start, h.ActionType);
    }

    /// <summary>The cut-over of one model (see the file comment); the caller runs it in one transaction. The old tables are read and closed through <paramref name="db"/>.</summary>
    public static async Task<CutoverReport> RunAsync(PEMSDbContext db, RecordType type, ModelFlow flow, CutoverLegacy legacy, ShippedWorkflow old, ICutoverTarget target, CancellationToken ct)
    {
        var report = new CutoverReport(type.Key);
        if (await target.DoneAsync(ct)) { report.AlreadyDone = true; return report; }
        var statusField = ModelFlow.StatusField(type)!;

        var definitions = await db.WorkflowDefinitions.Where(d => d.Module == old.Module && d.Category == old.Context).Select(d => d.WorkflowDefinitionId).ToListAsync(ct);
        var versions = await db.WorkflowVersions.Where(v => definitions.Contains(v.WorkflowDefinitionId)).Select(v => v.WorkflowVersionId).ToListAsync(ct);
        var stageRows = await db.WorkflowStages.Where(s => versions.Contains(s.WorkflowVersionId)).ToListAsync(ct);
        var stageKeys = stageRows.Select(s => (s.WorkflowStageId, Key: KeyOf(old, s))).Where(s => s.Key is not null).ToDictionary(s => s.WorkflowStageId, s => s.Key!);
        var map = StoredMap(old, stageRows, legacy);

        var instances = await db.WorkflowInstances.Where(i => i.BusinessObjectType == legacy.RecordType && versions.Contains(i.WorkflowVersionId)).ToListAsync(ct);
        var instanceIds = instances.Select(i => i.WorkflowInstanceId).ToList();
        var history = await db.WorkflowHistories.Where(h => instanceIds.Contains(h.WorkflowInstanceId)).ToListAsync(ct);
        var pending = (await db.WorkflowInstanceStages.Include(s => s.Candidates).Where(s => instanceIds.Contains(s.WorkflowInstanceId) && s.Status == "Pending").ToListAsync(ct))
            .ToLookup(s => s.WorkflowInstanceId);
        var employees = history.Select(h => h.UserId).Concat(instances.Select(i => i.InitiatedById)).OfType<int>().Distinct().ToList();
        var userNames = (await db.Users.Where(u => u.EmployeeId != null && employees.Contains(u.EmployeeId.Value)).Select(u => new { u.EmployeeId, u.UserName }).ToListAsync(ct))
            .GroupBy(u => u.EmployeeId!.Value).ToDictionary(g => g.Key, g => g.First().UserName ?? "");

        var byRecord = instances.ToLookup(i => i.BusinessObjectId);
        var byInstance = history.ToLookup(h => h.WorkflowInstanceId);
        foreach (var row in await target.RecordsAsync(ct))
        {
            report.Records++;
            if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } id) continue;
            var mine = byRecord[id].OrderByDescending(i => i.StartDate).ThenByDescending(i => i.WorkflowInstanceId).ToList();
            var newest = mine.FirstOrDefault();
            var stored = row.GetValueOrDefault(statusField.Name);
            var before = newest is null ? null : LegacyStages.Before(newest, stageKeys, history, stageRows);   // SCRUM-1386
            if ((before is null ? StatusOf(newest, stageKeys, stored, map, legacy, flow) : legacy.Stages.GetValueOrDefault(before)) is not { } status)
            {
                report.Unknown.Add(newest is null ? $"record {id}: the stored status '{stored}'" : $"record {id}: instance {newest.WorkflowInstanceId} ({newest.Status})");
                continue;
            }

            // ruling 1: a never-started record whose initial status is responsible starts as record.create starts it, by its creator
            if (newest is null && stored is null && flow.Status(status) is { Responsible: true })
            {
                var creator = row.GetValueOrDefault(RecordSql.SystemName(type, "createdBy")) as string;
                if (await ModelFlowActors.EmployeeOfAsync(db, creator, ct) is null)
                {
                    report.Unknown.Add($"record {id}: its creator '{creator}' has no employee to start the flow");
                    continue;
                }
                row[statusField.Name] = status;
                if (await target.StartAsync(row, creator!, ct) is not null) { report.Unknown.Add($"record {id}: the start into '{status}' was refused"); continue; }
                await target.SetStatusAsync(id, status, ct);
                report.Started++;
                report.Changed++;
                continue;
            }

            if (!Equals(stored, status)) { await target.SetStatusAsync(id, status, ct); report.Changed++; }

            foreach (var (h, instance) in mine.SelectMany(i => byInstance[i.WorkflowInstanceId], (i, h) => (h, i)).OrderBy(x => x.h.ActionDate).ThenBy(x => x.h.WorkflowHistoryId))
            {
                var carried = HistoryRow(h, instance, stageKeys, legacy, flow, userNames);
                await target.AddHistoryAsync(id, carried, ct);
                report.History++;
                if (carried.CreatedBy is null) report.HistoryWithoutUser++;
            }

            foreach (var instance in mine.Where(i => i.Status == "Running"))
            {
                var open = pending[instance.WorkflowInstanceId].ToList();
                if (instance == newest && before is null && open.Count > 0)
                {
                    await CarryTaskAsync(target, id, status, instance, open, ct);
                    report.Tasks++;
                }
                Close(db, flow, instance, open);
                report.Closed++;
            }
            if (before is null) continue;
            report.Added.Add(LegacyStages.Line(id, newest!, stageRows, before));
            row[statusField.Name] = status;
            if (await target.EnterAsync(row, status, newest!.InitiatedById, ct) is not null) report.Unknown.Add($"record {id}: nobody can take the step '{status}'");
        }
        await db.SaveChangesAsync(ct);
        await target.LedgerAsync(report, ct);
        return report;
    }

    /// <summary>The open stages of a running instance as the open task of its record, with the candidates as they are, never resolved again.</summary>
    private static async Task CarryTaskAsync(ICutoverTarget target, int id, string status, WorkflowInstance instance, List<WorkflowInstanceStage> open, CancellationToken ct)
    {
        var current = open.FirstOrDefault(s => s.WorkflowStageId == instance.CurrentStageId) ?? open[0];
        var entered = DateTime.SpecifyKind(open.Min(s => s.AssignedDate), DateTimeKind.Local).ToUniversalTime();
        var task = await target.OpenTaskAsync(id, status, entered, current.ResolutionState, current.ResolutionDetails, ct);
        foreach (var c in open.SelectMany(s => s.Candidates).OrderBy(c => c.WorkflowInstanceStageCandidateId))
            await target.AddCandidateAsync(task, new FlowCandidate(c.EmployeeId, c.IsSelected, c.Reason), ct);
    }

    /// <summary>Marks a running instance and its open stages as migrated, with a history row that says so.</summary>
    private static void Close(PEMSDbContext db, ModelFlow flow, WorkflowInstance instance, List<WorkflowInstanceStage> open)
    {
        foreach (var s in open) s.Status = "Migrated";
        db.WorkflowHistories.Add(new WorkflowHistory
        {
            WorkflowInstanceId = instance.WorkflowInstanceId, FromStageId = instance.CurrentStageId, ToStageId = null, ActionType = "Migrate", Decision = "Migrate",
            Comment = "cut over to the model flow " + flow.ModelKey, ActionDate = DateTime.Now,
        });
        instance.Status = "Migrated";
    }

    /// <summary>
    /// The problems of a flow's <c>legacy</c> block against the old workflow: the old workflow and the record type are named, every old stage key is mapped to a status of the flow, and so is
    /// each of the four ends. Empty for a flow with no block or an EF entity block (IC1).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Problems(JsonObject root, ModelFlow flow, ShippedWorkflow? old)
    {
        if (CutoverLegacy.Of(root) is not { } legacy) return [];
        var errors = new List<DefinitionFieldError>();
        bool Known(string? slug) => slug is not null && flow.Status(slug) is { Retired: false };
        if (old is null) errors.Add(new("/legacy/workflow", "unknown", "Def_Err_UnknownField", $"legacy.workflow '{legacy.Workflow}' is not a published workflow."));
        if (legacy.RecordType.Length == 0) errors.Add(new("/legacy/recordType", "required", "Def_Err_Required", "legacy.recordType is the record type the old instances are bound to."));
        foreach (var stage in old?.Stages ?? [])
            if (!Known(legacy.Stages.GetValueOrDefault(stage.Key)))
                errors.Add(new($"/legacy/stages/{stage.Key}", "unmapped", "Def_Err_UnknownField", $"The old stage '{stage.Key}' is not mapped to a status of the flow."));
        foreach (var (name, slug) in new[] { ("completed", legacy.Completed), ("rejected", legacy.Rejected), ("returned", legacy.Returned), ("cancelled", legacy.Cancelled) })
            if (!Known(slug)) errors.Add(new($"/legacy/{name}", "unmapped", "Def_Err_UnknownField", $"legacy.{name} must be a status of the flow."));
        return errors;
    }
}

/// <summary>SCRUM-1303 (C2): the keyed check of a model flow's <c>legacy</c> block (<see cref="ModelFlowCutover.Problems"/>); an EF entity block is left to E2 IC1's check.</summary>
public sealed class ModelFlowCutoverCheck(IDefinitionStore store) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Workflow;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return []; }
        if (root is null || CutoverLegacy.Of(root) is not { } legacy || ModelFlow.Parse(key, payloadJson) is not { } flow) return [];
        var app = string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim();
        var old = legacy.Workflow.Length > 0 && await store.GetPublishedAsync(SlugKinds.Workflow, legacy.Workflow, app, ct) is { } published ? ShippedWorkflow.Parse(published.PayloadJson).Workflow : null;
        return ModelFlowCutover.Problems(root, flow, old);
    }
}

/// <summary>SCRUM-1303 (C2): the cut-over's writes to the model, its history, the task tables and the ledger.</summary>
public sealed class SqlCutoverTarget(IServiceProvider services, PEMSDbContext db, RecordType type, ModelFlow flow, CutoverLegacy legacy) : ICutoverTarget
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

    private string Module => RecordSql.IsModelKey(type.Key, out var module, out _) ? module : "";
    private string Model => RecordSql.IsModelKey(type.Key, out _, out var model) ? model : "";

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

    public Task AddCandidateAsync(int task, FlowCandidate candidate, CancellationToken ct)
        => RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [task, candidate.Employee, candidate.Selected, candidate.Reason, Actor], ct);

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
        => RecordDb.ExecuteAsync(db, ModelSql.Ledger, [Module, Model, 0, ModelFlowCutover.LedgerChange, legacy.Workflow, report.Summary(), report.Complete ? "applied" : "failed",
            report.Complete ? null : string.Join("; ", report.Unknown), Actor, null], ct);
}

/// <summary>
/// SCRUM-1303 (C2): the start step: once per published model flow with a <c>legacy</c> block (not an EF entity block), after the start appliers (the schema applier's legacy move) ran, the
/// cut-over in one transaction. A model whose run fails is logged and left for the next start; the others go on.
/// </summary>
public sealed class ModelFlowCutoverStep(IServiceScopeFactory scopes, ILogger<ModelFlowCutoverStep> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var store = services.GetRequiredService<IDefinitionStore>();
        var db = services.GetRequiredService<PEMSDbContext>();
        // SCRUM-1359: under the start lock, so two instances that start together never both carry a model over
        await using var startLock = await PEMS.Persistence.Initialization.StartLock.AcquireAsync(db, services.GetService<PEMS.Persistence.Initialization.StartLockOptions>(), logger, cancellationToken);
        foreach (var published in await store.ListPublishedAsync(SlugKinds.Workflow, "core", cancellationToken))
        {
            if (!RecordSql.IsModelKey(published.Key, out _, out _) || CutoverLegacy.Of(JsonNode.Parse(published.PayloadJson)) is not { } legacy) continue;
            var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(published.Key, cancellationToken);
            var flow = ModelFlow.Parse(published.Key, published.PayloadJson);
            var old = await store.GetPublishedAsync(SlugKinds.Workflow, legacy.Workflow, "core", cancellationToken) is { } o ? ShippedWorkflow.Parse(o.PayloadJson).Workflow : null;
            if (type is null || flow is null || old is null || ModelFlow.StatusField(type) is null)
            {
                logger.LogWarning("The cut-over of {Model} waits: its model, flow, status field or old workflow {Workflow} is not published.", published.Key, legacy.Workflow);
                continue;
            }
            try
            {
                var report = await RecordTransaction.RunAsync(db, () => ModelFlowCutover.RunAsync(db, type, flow, legacy, old, new SqlCutoverTarget(services, db, type, flow, legacy), cancellationToken),
                    _ => true, cancellationToken);
                if (!report.AlreadyDone) logger.Log(report.Complete && report.Added.Count == 0 ? LogLevel.Information : LogLevel.Warning, "Cut-over {Summary}. Unknown: {Unknown}", report.Summary(), string.Join("; ", report.Unknown.Concat(report.Added)));
            }
            catch (Exception e) when (e is DbException or DbUpdateException or InvalidOperationException)
            {
                db.ChangeTracker.Clear();
                logger.LogError(e, "The cut-over of {Model} failed and was undone; it runs again at the next start.", published.Key);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
