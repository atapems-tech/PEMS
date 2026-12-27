using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// the cut-over of the EF entity flows, once per model whose published flow has an EF <c>legacy</c> block, at start after the module-data appliers (the admin
/// tables exist then). In one transaction per model: the status column is mapped through <c>legacy.values</c> (the column decides first; an unmapped value or a
/// disagreeing instance is reported and the column wins); an agreeing running instance carries its open task and candidates over unchanged; the old instance
/// history (Map 2) and every <c>legacy.histories</c> table become model history rows, merged in time order and not de-duplicated; the running instances of that
/// business-object type are closed as <c>Migrated</c>; a ledger row makes it run once. SQL Server only: an in-memory world skips it.
/// </summary>
public static class EntityFlowCutoverRun
{
    /// <summary>The ledger change of a model's cut-over, and the actor of the rows it writes.</summary>
    public const string Change = "entity-cutover";

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) return [];
        var store = services.GetRequiredService<IDefinitionStore>();
        var registry = new RecordTypeRegistry(store);
        var problems = new List<string>();
        foreach (var published in await store.ListPublishedAsync(SlugKinds.Workflow, "core", ct))
        {
            JsonObject? root;
            try { root = JsonNode.Parse(published.PayloadJson) as JsonObject; }
            catch (System.Text.Json.JsonException) { continue; }
            if (EntityFlowCutover.Parse(root?["legacy"]) is not { } legacy) continue;
            if (ModelFlow.Parse(published.Key, published.PayloadJson) is not { } flow || await registry.GetAsync(published.Key, ct) is not { } type
                || ModelFlow.StatusField(type) is null)
            {
                problems.Add($"{published.Key}: the flow, its model or the model's status field is not published; the entity cut-over waits.");
                continue;
            }
            if (type.Adopt is not null && ModelAdoptions.TableOf(type.Key) is null)
            {
                problems.Add($"{type.Key}: the adopted table is not resolved (see the adoption problems); the entity cut-over waits.");
                continue;
            }
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            try
            {
                if (await new CutoverWriter(db, type, type.Key, Change).DoneAsync(Change, ct)) continue;
            }
            // the admin tables are not made yet: the next start runs it
            catch (SqlException e) when (ModelFlowActors.NotMadeYet(e.Number)) { return problems; }

            // one transaction per model, inside the context's execution strategy (a retry runs the whole body again, after the rollback)
            var report = new List<string>();
            var held = false;
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                report = [];
                held = !await new Run(services, db, type, flow, legacy, report).CutOverAsync(ct);
                // a row no case holds for undoes the whole cut-over of the model; nothing is written, not even the ledger row, so the next start runs it again
                if (held) { await tx.RollbackAsync(ct); return; }
                var clean = report.Count == 0;
                await RecordDb.ExecuteAsync(db, ModelSql.Ledger,
                    [module, model, null, Change, legacy.Entity, null, clean ? "applied" : "failed", clean ? null
                        : string.Join(Environment.NewLine, report), Change, null], ct);
                await tx.CommitAsync(ct);
            });
            db.ChangeTracker.Clear();
            problems.AddRange(report.Select(r => $"{type.Key}: {r}"));
            if (held)
                problems.Add($"{type.Key}: the entity cut-over was rolled back (a row no legacy.cases entry holds for); it runs again at the next start.");
        }
        return problems;
    }

    /// <summary>The old runs of the business-object type (an entity with no platform flow has none), with their history, their stages, and the
    /// <c>legacy.stages</c> key of every stage it knows.</summary>
    private sealed record OldRuns(List<WorkflowInstance> Instances, List<WorkflowHistory> Steps, List<WorkflowStage> Stages, Dictionary<int, string> Known)
    {
        /// <summary>The newest run of each record supplies its open task.</summary>
        public Dictionary<int, WorkflowInstance> Newest { get; } = Instances.GroupBy(i => i.BusinessObjectId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.WorkflowInstanceId).First());
    }

    /// <summary>The cut-over of one model, in the caller's transaction; what could not be carried is a line of <paramref name="report"/>.</summary>
    private sealed class Run(IServiceProvider services, PEMSDbContext db, RecordType type, ModelFlow flow, EntityFlowLegacy legacy, List<string> report)
    {
        private readonly CutoverWriter _write = new(db, type, type.Key, Change);

        /// <summary>False when a row fits no <c>legacy.cases</c> entry: the whole cut-over is held back.</summary>
        public async Task<bool> CutOverAsync(CancellationToken ct)
        {
            var field = ModelFlow.StatusField(type)!.Name;
            // the cases read the stored value as the table holds it (the raw column, before an adopted model's value map)
            var rawColumn = ModelAdoptions.WriteColumn(type, field, null).Column;
            var select = $"SELECT {RecordSql.Column(type, "id")}, {RecordSql.Column(type, field)}, {rawColumn} FROM {RecordSql.Quoted(type.Key)};";
            var rows = await RecordDb.RowsAsync(db, select, [], ["id", "status", "raw"], ct);
            var users = await db.Users.AsNoTracking().Where(u => u.EmployeeId != null && u.UserName != null)
                .Select(u => new { Employee = u.EmployeeId!.Value, u.UserName }).ToListAsync(ct);
            var userNames = users.GroupBy(u => u.Employee).ToDictionary(g => g.Key, g => g.First().UserName!);
            var old = await ReadAsync(ct);

            var complete = true;
            foreach (var row in rows)
                if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is { } id && !await RowAsync(id, row, old, ct)) complete = false;
            await CarryHistoryAsync(old, userNames, ct);
            await CloseAsync(old.Instances, ct);
            return complete;
        }

        private async Task<OldRuns> ReadAsync(CancellationToken ct)
        {
            var instances = legacy.HasInstanceStep
                ? await db.WorkflowInstances.Where(i => i.BusinessObjectType == legacy.BusinessObjectType).Include(i => i.CurrentStage).ToListAsync(ct)
                : [];
            var ids = instances.Select(i => i.WorkflowInstanceId).ToList();
            var versions = instances.Select(i => i.WorkflowVersionId).Distinct().ToList();
            var steps = await db.WorkflowHistories.AsNoTracking().Where(h => ids.Contains(h.WorkflowInstanceId)).OrderBy(h => h.WorkflowHistoryId)
                .ToListAsync(ct);
            var stages = await db.WorkflowStages.AsNoTracking().Where(s => versions.Contains(s.WorkflowVersionId)).ToListAsync(ct);
            var known = stages.ToDictionary(s => s.WorkflowStageId, s => EntityFlowCutover.StageKey(legacy, s.BusinessStatus, s.Name))
                .Where(s => legacy.Stages.ContainsKey(s.Value)).ToDictionary();
            return new OldRuns(instances, steps, stages, known);
        }

        /// <summary>One record: its status, its open task and where it goes on. False when no case holds for it.</summary>
        private async Task<bool> RowAsync(int id, Dictionary<string, object?> row, OldRuns old, CancellationToken ct)
        {
            var stored = row.GetValueOrDefault("status") as string;
            var instance = old.Newest.GetValueOrDefault(id);
            var running = instance is { Status: "Running" };
            var stage = running && instance!.CurrentStage is { } current ? EntityFlowCutover.StageKey(legacy, current.BusinessStatus, current.Name) : null;
            // a row on a stage an administrator added goes on from the step before it; the open lines of the added stage are not those of that step
            var before = instance is null ? null : LegacyStages.Before(instance, old.Known, old.Steps, old.Stages);
            if (before is not null)
            {
                report.Add(LegacyStages.Line(id, instance!, old.Stages, before));
                (stage, running) = (before, false);
            }
            if (legacy.Cases.Count > 0)
            {
                // strict: the first case that holds decides; none holds is an unknown combination, which holds the whole cut-over back
                var raw = row.GetValueOrDefault("raw") is { } rawValue ? Convert.ToString(rawValue, CultureInfo.InvariantCulture) : null;
                var lines = running ? await OpenLinesAsync(instance!, ct) : [];
                var roles = lines.Select(l => l.AssignedToRole).ToList();
                var matched = EntityFlowCutover.CaseOf(legacy, raw, stage, roles) ?? (before is null ? null : EntityFlowCutover.CaseOf(legacy, raw, null, []));
                if (matched is null)
                {
                    report.Add($"{id}: no legacy.cases entry holds for the value '{raw}', the stage '{stage ?? "(no running instance)"}' and the open lines "
                        + $"[{string.Join(", ", roles)}].");
                    return false;
                }
                if (!string.Equals(matched.Status, stored, StringComparison.Ordinal)) await _write.SetStatusAsync(id, matched.Status, ct);
                // the open lines become the open task of the status the case names (a final status has none)
                if (running) await CarryAsync(id, matched.Status, instance!, lines, ct);
                await GoOnAsync(id, matched.Status, before, instance, ct);
                return true;
            }
            var decision = before is null ? EntityFlowCutover.Decide(legacy, stored, instance?.BusinessObjectType, stage)
                : EntityFlowCutover.DecideAdded(legacy, stored, before);
            if (decision.Report is { } line) report.Add($"{id}: {line}");
            if (decision.Status is { } status && !string.Equals(status, stored, StringComparison.Ordinal)) await _write.SetStatusAsync(id, status, ct);

            // the open task: only from a running instance that agrees with the column (a disagreeing one would hand its candidates a status they were not
            // resolved for)
            if (running && decision is { InstanceStep: true, Report: null, Status: { } open })
                await CarryAsync(id, open, instance!, await OpenLinesAsync(instance!, ct), ct);
            if (EntityFlowCutover.TakesUp(legacy, flow, decision, running))
                await legacy.Unstarted!.TakeUpAsync(services, db, type, flow, id, decision.Status!, ct);
            else if (decision is { Report: null, Status: { } entered }) await GoOnAsync(id, entered, before, instance, ct);
            return true;
        }

        /// <summary>A record that stood on an added stage (<paramref name="before"/> is the step before it) enters its status; for any other nothing
        /// happens.</summary>
        private async Task GoOnAsync(int id, string status, string? before, WorkflowInstance? instance, CancellationToken ct)
        {
            if (before is null || flow.Status(status) is not { Final: false }) return;
            if (await LegacyStages.EnterAsync(services, db, type, flow, id, status, instance!.InitiatedById, null, ct) is not null)
                report.Add($"{id}: nobody can take the step '{status}'.");
        }

        /// <summary>The open lines of the stage a running instance stands on, with their people.</summary>
        private Task<List<WorkflowInstanceStage>> OpenLinesAsync(WorkflowInstance instance, CancellationToken ct)
            => db.WorkflowInstanceStages.AsNoTracking().Include(s => s.Candidates)
                .Where(s => s.WorkflowInstanceId == instance.WorkflowInstanceId && s.WorkflowStageId == instance.CurrentStageId && s.Status == "Pending")
                    .ToListAsync(ct);

        /// <summary>The open lines become the open task of <paramref name="status"/>, with their people and votes; none for a final status or without a
        /// line.</summary>
        private async Task CarryAsync(int id, string status, WorkflowInstance instance, List<WorkflowInstanceStage> lines, CancellationToken ct)
        {
            if (flow.Status(status) is not { Final: false } entered || EntityFlowCutover.Carry(lines.Select(Pending).ToList()) is not { } carried) return;
            var task = await _write.OpenTaskAsync(id, status, carried.EnteredAt, carried.State, carried.Details, ct);
            foreach (var candidate in carried.Candidates) await _write.AddCandidateAsync(task, candidate, ct);
            if (entered.Vote is not { } vote) return;
            // the votes of the old stage's lines go on, so its participants vote on and a vote already given counts
            var stage = instance.CurrentStageId!.Value;
            var votes = await db.WorkflowInstanceStages.AsNoTracking()
                .Where(s => s.WorkflowInstanceId == instance.WorkflowInstanceId && s.WorkflowStageId == stage)
                .OrderBy(s => s.WorkflowInstanceStageId).Select(s => new OldLine(s.AssignedToRole, s.AssignedToEmployeeId, s.Status, s.Decision, s.ActionDate))
                    .ToListAsync(ct);
            foreach (var carriedVote in EntityFlowCutover.Votes(votes, vote.Each?.LegacyRole)) await _write.AddVoteAsync(task, id, status, carriedVote, ct);
        }

        private static PendingStage Pending(WorkflowInstanceStage line)
            => new(line.AssignedDate, line.ResolutionState, line.ResolutionDetails,
                line.Candidates.OrderBy(c => c.WorkflowInstanceStageCandidateId).Select(c => new FlowCandidate(c.EmployeeId, c.IsSelected, c.Reason)).ToList());

        /// <summary>The history of every record on the old flow, from its instances (Map 2) and from the status history tables, written to the history of the
        /// model.</summary>
        private async Task CarryHistoryAsync(OldRuns old, Dictionary<int, string> userNames, CancellationToken ct)
        {
            var statuses = old.Known.ToDictionary(s => s.Key, s => legacy.Stages[s.Value]);
            var byId = old.Instances.ToDictionary(i => i.WorkflowInstanceId);
            var history = old.Steps.Select(h => EntityFlowCutover.InstanceHistory(flow, legacy, h, byId[h.WorkflowInstanceId], statuses, userNames)).ToList();
            foreach (var map in legacy.Histories) history.AddRange(await StatusHistoryAsync(map, userNames, ct));

            // every record's carried history in time order (stable: the old order within one time), not de-duplicated (G13)
            foreach (var h in history.GroupBy(h => h.Record).SelectMany(record => record.OrderBy(h => h.At)))
                await _write.AddHistoryAsync(h with { Comment = h.Comment is { Length: > ModelFlows.MaxComment } text ? text[..ModelFlows.MaxComment]
                    : h.Comment }, ct);
        }

        /// <summary>The rows of one <c>*StatusHistory</c> table, read through the EF model.</summary>
        private async Task<IReadOnlyList<EntityHistoryInsert>> StatusHistoryAsync(EntityHistoryMap map, Dictionary<int, string> userNames, CancellationToken ct)
        {
            var (sql, problem) = EntityFlowCutover.HistorySelect(db.Model, map);
            if (sql is null) { report.Add(problem!); return []; }
            string?[] columns = [map.Key, map.From, map.To, map.By, map.At, map.Comment];
            var names = columns.Select((name, i) => string.IsNullOrEmpty(name) ? "#" + i.ToString(CultureInfo.InvariantCulture) : name).ToList();
            var result = EntityFlowCutover.HistoryOf(legacy, map, await RecordDb.RowsAsync(db, sql, [], names, ct), [], UserOf);
            if (result.UnknownUsers > 0) report.Add($"{map.Table}: {result.UnknownUsers} row(s) name an employee with no user; their created-by is empty.");
            if (result.UnmappedValues > 0) report.Add($"{map.Table}: {result.UnmappedValues} status value(s) are not in legacy.values; kept as stored.");
            var carried = new List<EntityHistoryInsert>();
            foreach (var row in result.Rows)
                if (int.TryParse(row.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var record))
                    carried.Add(EntityFlowCutover.FromStatusHistory(flow, record, row));
            return carried;

            string? UserOf(object? employee) => ModelFlowActors.Employee(employee) is { } e ? userNames.GetValueOrDefault(e) : null;
        }

        /// <summary>Closes the running instances of this type, so MyWork (Running and Pending only) drops them in the same transaction.</summary>
        private async Task CloseAsync(List<WorkflowInstance> instances, CancellationToken ct)
        {
            foreach (var instance in instances.Where(i => i.Status == "Running"))
                CutoverWriter.Close(db, flow, instance,
                    await db.WorkflowInstanceStages.Where(s => s.WorkflowInstanceId == instance.WorkflowInstanceId && s.Status == "Pending").ToListAsync(ct));
            await db.SaveChangesAsync(ct);
        }
    }
}

/// <summary>Runs <see cref="EntityFlowCutoverRun"/> once at start (after the module-data appliers, which run before the host starts); problems are
/// logged.</summary>
public sealed class EntityFlowCutoverStart(IServiceScopeFactory scopes, ILogger<EntityFlowCutoverStart> log) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        // under the start lock, so two instances that start together never both carry a model over (the ledger row is read before the transaction)
        await using var startLock = await PEMS.Persistence.Initialization.StartLock.AcquireAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(),
            scope.ServiceProvider.GetService<PEMS.Persistence.Initialization.StartLockOptions>(), log, cancellationToken);
        foreach (var problem in await EntityFlowCutoverRun.ApplyAsync(scope.ServiceProvider, cancellationToken))
            log.LogWarning("Entity flow cut-over: {Problem}", problem);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
