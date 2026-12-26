using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1303 (redesign C3): the tasks of model flows in MyWork. A record is a row of the user's inbox when it has an open [admin].[workflow-task] (ruling 4: no open task, no row) and the user may
// take one of the steps that leave its status, by the checks the move makes (ModelFlows.CheckAsync), split so that nothing runs per row against the database:
// - the gate (the step's roles and the permission m.x.<t>, ModelFlows.RefusalAsync) once per transition of the model;
// - the rows: one query per page of a model (MaxPerModel rows, the user's own tasks first, then the newest; SCRUM-1417: the next page is read while the rules below leave too few items, at most
//   MaxPages): the records in a role status the gate leaves open, through row access, and the records of the user's selected candidate tasks, which
//   row access does not hide (ruling 3); with each its open task and its initiator; plus one query for the user's candidate tasks across all models;
// - in memory: on a responsible status the candidate and initiator rules (ModelFlowActors.MayAct, the old inbox's WorkflowRuntimeService.cs:812-817), separation of duties, then the condition.
// The row key is minus the task id, so it never collides with a platform row; due and overdue are B3's, from the task's entry.

/// <summary>SCRUM-1303 (C3): one record of a model as the inbox reads it: its values, its open task (id, status, entry), its initiator and whether the user is a selected candidate of that task.</summary>
public sealed record InboxRow(IReadOnlyDictionary<string, object?> Record, int Task, string? TaskStatus, DateTime EnteredAt, int? Initiator, bool Selected);

/// <summary>SCRUM-1303 (C3): the inbox of model flows (see the file comment). <see cref="Items"/> is pure, so the rules are tested without a database.</summary>
public static class ModelInbox
{
    /// <summary>The most rows one model gives the inbox.</summary>
    public const int MaxPerModel = 200;

    /// <summary>SCRUM-1417: the most pages of <see cref="MaxPerModel"/> rows read of one model to find what the user may act on.</summary>
    public const int MaxPages = 10;

    public const string CandidateTasksSelect = """
        SELECT DISTINCT t.[id], t.[module], t.[model], t.[record] FROM [admin].[workflow-task] AS t JOIN [admin].[workflow-candidate] AS c ON c.[task] = t.[id]
        WHERE c.[employee] = @p0 AND c.[selected] = 1 AND t.[closed-at] IS NULL;
        """;

    /// <summary>The transitions of <paramref name="flow"/> the user passes the gate of (roles and permission, <see cref="ModelFlows.RefusalAsync"/>, and the permission of its named gate): one check per transition, never per row.</summary>
    public static async Task<IReadOnlySet<string>> GateAsync(IServiceProvider services, RecordType type, ModelFlow flow, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        // SCRUM-1350: a step with a named gate also needs the permission the gate names (its row conditions are asked by the move itself)
        var bound = flow.Transitions.Any(t => !t.Retired && t.Gate is not null) ? await RecordRowAccess.BindAsync(services, type, roles, ct) : type;
        foreach (var t in flow.Transitions.Where(t => !t.Retired && !(type.StepsByRole && t.ByVote)))   // SCRUM-1399: a vote there belongs to its participants (Voting)
            if (await ModelFlows.RefusalAsync(services, type, t, roles, ct) is null && (t.Gate is not { } gate || RecordGates.Possible(bound, gate))) open.Add(t.Slug);
        return open;
    }

    /// <summary>SCRUM-1399: the statuses whose votes a role alone gives, with the step that approves; their records are listed for the participants who have not voted.</summary>
    public static IReadOnlyDictionary<string, string> Voting(RecordType type, ModelFlow flow)
        => type.StepsByRole ? flow.Statuses.Where(s => s.Vote is not null && !s.Final && !s.Retired).ToDictionary(s => s.Slug, s => s.Vote!.Approve, StringComparer.Ordinal) : new Dictionary<string, string>();

    /// <summary>The condition of a step over the record and the user, as the move works it out (ModelFlows.CheckAsync); SCRUM-1417: a condition that cannot be worked out
    /// leaves the task listed: the move refuses and says why, where a hidden task would wait unseen.</summary>
    public static bool Holds(FlowTransition transition, IReadOnlyDictionary<string, object?> record, IReadOnlyCollection<string> roles, string? userName)
        => Holds(transition, record, FlowUser.Of(userName, roles));

    /// <summary>SCRUM-1250 (E5): the same with the user of <see cref="FlowUser"/> (its employee and discipline when they were read).</summary>
    public static bool Holds(FlowTransition transition, IReadOnlyDictionary<string, object?> record, FlowUser user)
    {
        try
        {
            if (transition.Denied(record, user) is not null) return false;   // SCRUM-1350
            if (transition.Condition is not { Length: > 0 } condition) return true;
            var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["record"] = record.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal),
                ["user"] = user.Root(),
            }, DateTime.Now);
            return ExpressionCompiler.Compile(condition, SlugWorkflowShape.ConditionRoots).EvaluateCondition(context);
        }
        catch (ExpressionException) { return true; }
    }

    /// <summary>
    /// The inbox items of one model: each row (in order, at most <see cref="MaxPerModel"/>) in a live, not final status with a step the user may take: in <paramref name="open"/> (the gate), on a
    /// responsible status a selected candidate who is not the initiator, separation of duties, then <paramref name="condition"/>. <paramref name="now"/> is the local time the due date is compared with.
    /// SCRUM-1250 (E4): a step marked <c>"inbox": false</c> never makes a row.
    /// </summary>
    public static IReadOnlyList<MyApprovalItemDto> Items(RecordType type, ModelFlow flow, IReadOnlyList<InboxRow> rows, IReadOnlySet<string> open, int? actor,
        Func<FlowTransition, IReadOnlyDictionary<string, object?>, bool> condition, string? moduleEn, string? moduleFa, DateTime now)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out _);
        var items = new List<MyApprovalItemDto>();
        if (ModelFlow.StatusField(type) is not { } statusField) return items;
        foreach (var row in rows)
        {
            if (items.Count == MaxPerModel) break;
            if (flow.Status(flow.Current(row.Record.GetValueOrDefault(statusField.Name))) is not { Final: false, Retired: false } status
                || ModelFlowActors.Employee(row.Record.GetValueOrDefault("id")) is not { } id)
                continue;
            var parties = new FlowParties(actor, row.Initiator)
            {
                Task = new FlowTask(row.Task, row.TaskStatus ?? status.Slug, row.EnteredAt, row.Selected && actor is { } a ? new[] { new FlowCandidate(a, true, null) } : Array.Empty<FlowCandidate>()),
            };
            if (!flow.Leaving(status.Slug).Any(t => t.Inbox && open.Contains(t.Slug) && MayAct(t, parties) && condition(t, row.Record))) continue;
            var due = ModelFlow.Due(status, [row.EnteredAt]);
            items.Add(new MyApprovalItemDto
            {
                WorkflowInstanceId = 0,
                WorkflowInstanceStageId = -row.Task,
                Module = module,
                ModuleTitle = moduleEn,
                ModuleTitleFa = moduleFa,
                BusinessObjectType = type.Key,
                Flow = type.Beside,
                BusinessObjectId = id,
                StageName = status.En ?? status.Fa ?? status.Slug,
                StageNameFa = status.Fa,
                AssignedDate = row.EnteredAt,
                DueDate = due,
                IsOverdue = ModelFlow.Overdue(due, now),
                IsPersonal = status.Responsible,
                RecordPath = type.StepsByRole ? null : type.DetailOf(id),   // SCRUM-1250 (T3): the page the model names as its detail page
            });
        }
        return items;
    }

    // the order of ModelFlows.CheckAsync after the gate: on a responsible status the no-employee, initiator and candidate rules, then separation of duties
    private static bool MayAct(FlowTransition t, FlowParties parties)
    {
        if (!ModelFlowActors.Needs(t)) return true;
        if (t.FromResponsible && ModelFlowActors.MayAct(t, parties.Task, parties.Actor, parties.Initiator) is not null) return false;
        return ModelFlowActors.Refusal(t, parties) is null;
    }

    /// <summary>The user's open tasks where they are a selected candidate, across all models; empty when the task tables are not made yet.</summary>
    public static async Task<IReadOnlyList<(int Task, string Module, string Model, int Record)>> CandidateTasksAsync(PEMSDbContext db, int employee, CancellationToken ct)
    {
        try
        {
            return (await RecordDb.RowsAsync(db, CandidateTasksSelect, [employee], ["id", "module", "model", "record"], ct))
                .Select(r => (ModelFlowActors.Employee(r["id"]) ?? 0, r["module"] as string ?? "", r["model"] as string ?? "", ModelFlowActors.Employee(r["record"]) ?? 0)).ToList();
        }
        catch (SqlException e) when (ModelFlowActors.NotMadeYet(e.Number)) { return []; }
    }

    /// <summary>
    /// SCRUM-1417: the items of one model from its pages of rows: read until <see cref="MaxPerModel"/> items are found, the rows end, or <see cref="MaxPages"/> are read (<c>Cut</c>: there are more).
    /// </summary>
    public static async Task<(IReadOnlyList<MyApprovalItemDto> Items, bool Cut)> CollectAsync(Func<int, Task<IReadOnlyList<InboxRow>>> page, Func<IReadOnlyList<InboxRow>, IReadOnlyList<MyApprovalItemDto>> items)
    {
        var found = new List<MyApprovalItemDto>();
        for (var number = 0; number < MaxPages; number++)
        {
            var rows = await page(number);
            found.AddRange(items(rows).Take(MaxPerModel - found.Count));
            if (found.Count == MaxPerModel || rows.Count < MaxPerModel) return (found, false);
        }
        return (found, true);
    }

    /// <summary>
    /// The rows of page <paramref name="page"/> of one model for the inbox, in one query: the records in <paramref name="roleStatuses"/> the user may see (row access), and the records <paramref name="candidateRecords"/> (row
    /// access does not apply to a selected candidate, ruling 3); each with its open task (none: not read) and its initiator (the newest start row, as <see cref="ModelFlowActors.InitiatorAsync"/>).
    /// </summary>
    public static async Task<IReadOnlyList<InboxRow>> RowsAsync(PEMSDbContext db, RecordType type, ModelFlow flow, IReadOnlyList<string> roleStatuses, IReadOnlyList<int> candidateRecords,
        IReadOnlySet<int> selectedTasks, IReadOnlyCollection<string> roles, string? userName, int page, CancellationToken ct)
    {
        var voting = Voting(type, flow).Keys.ToList();
        if (ModelFlow.StatusField(type) is not { } statusField || (roleStatuses.Count == 0 && candidateRecords.Count == 0 && voting.Count == 0)) return [];
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        var parameters = new List<object?> { module, model, MaxPerModel, page * MaxPerModel };
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }

        var any = new List<string>();
        var place = type.Beside is null ? RecordSql.Column(type, statusField.Name) : "t.[inbox:status]";
        string In(IEnumerable<string> values) => $"IN ({string.Join(", ", values.Select(v => Param(v)))})";
        if (roleStatuses.Count > 0)
        {
            var inStatus = $"{place} {In(roleStatuses)}";
            any.Add(!type.StepsByRole && RecordRowAccess.Condition(type, roles, userName, Param) is { } seen ? $"({inStatus} AND {seen})" : inStatus);
        }
        if (voting.Count > 0 && roles.Count > 0)
            any.Add($"({place} {In(voting)} AND EXISTS (SELECT 1 FROM [admin].[workflow-vote] AS v WHERE v.[task] = t.[inbox:task] AND v.[decision] = N'Pending' AND v.[participant] {In(roles.Select(r => "role:" + r))}))");
        if (any.Count == 0 && candidateRecords.Count == 0) return [];
        var id = RecordSql.Sys(type, "id");
        var mine = candidateRecords.Count > 0 ? $"{id} IN ({string.Join(", ", candidateRecords.Select(r => Param(r)))})" : null;
        if (mine is not null) any.Add(mine);
        var starts = string.Concat(flow.Transitions.Where(t => t.Start).Select((t, i) => (i == 0 ? " OR [transition] IN (" : ", ") + Param(t.Slug)));
        if (starts.Length > 0) starts += ")";

        var names = RecordFields.All(type);
        // SCRUM-1250: the columns without the alias r: an adopted model's column may be an expression (the CASE of its stored values), and t and h expose only [inbox:*] columns, so no name is ambiguous
        var sql = $"""
            SELECT {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))}, t.[inbox:task], t.[inbox:status], t.[inbox:entered], h.[inbox:initiator]
            FROM {RecordSql.Quoted(type.Key)} AS r
            CROSS APPLY (SELECT TOP (1) [id] AS [inbox:task], [status] AS [inbox:status], [entered-at] AS [inbox:entered] FROM [admin].[workflow-task]
                WHERE [module] = @p0 AND [model] = @p1 AND [record] = r.{id} AND [closed-at] IS NULL ORDER BY [id] DESC) AS t
            OUTER APPLY (SELECT TOP (1) [employee] AS [inbox:initiator] FROM [admin].[workflow-history]
                WHERE [module] = @p0 AND [model] = @p1 AND [record] = r.{id} AND ISNULL([legacy], 0) = 0 AND ([transition] IS NULL{starts}) ORDER BY [id] DESC) AS h
            WHERE {string.Join(" OR ", any)}
            ORDER BY {(mine is null ? "" : $"CASE WHEN {mine} THEN 0 ELSE 1 END, ")}t.[inbox:task] DESC OFFSET @p3 ROWS FETCH NEXT @p2 ROWS ONLY;
            """;
        List<Dictionary<string, object?>> read;
        try { read = await RecordDb.RowsAsync(db, sql, parameters, [.. names, "inbox:task", "inbox:status", "inbox:entered", "inbox:initiator"], ct); }
        catch (SqlException e) when (ModelFlowActors.NotMadeYet(e.Number)) { return []; }
        return read.Select(r =>
        {
            var task = ModelFlowActors.Employee(r["inbox:task"]) ?? 0;
            var entered = r["inbox:entered"] is DateTime at ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime() : default;
            var record = names.ToDictionary(n => n, n => r[n], StringComparer.Ordinal);
            if (type.Beside is not null) record[statusField.Name] = r["inbox:status"];   // SCRUM-1399
            return new InboxRow(record, task, r["inbox:status"] as string, entered, ModelFlowActors.Employee(r["inbox:initiator"]),
                selectedTasks.Contains(task));
        }).ToList();
    }

    /// <summary>The steps of <paramref name="flows"/> that wait for the user: the rows of <see cref="Items"/> of each.</summary>
    public static async Task<IReadOnlyList<MyApprovalItemDto>> PendingAsync(IServiceProvider services, IReadOnlyList<(RecordType Type, ModelFlow Flow)> flows, int employeeId, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        if (flows.Count == 0) return [];

        var db = services.GetRequiredService<PEMSDbContext>();
        int? actor = employeeId > 0 ? employeeId : null;
        var tasks = actor is { } employee ? await CandidateTasksAsync(db, employee, ct) : Array.Empty<(int Task, string Module, string Model, int Record)>();
        var selected = tasks.Select(t => t.Task).ToHashSet();
        var store = services.GetRequiredService<IDefinitionStore>();
        var titles = new Dictionary<string, (string? En, string? Fa)>(StringComparer.Ordinal);
        var items = new List<MyApprovalItemDto>();
        FlowUser? flowUser = null;
        foreach (var (type, flow) in flows)
        {
            RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
            var open = (await GateAsync(services, type, flow, roles, ct)).Concat(Voting(type, flow).Values).ToHashSet(StringComparer.Ordinal);
            var roleStatuses = flow.Statuses.Where(s => !s.Responsible && !s.Final && !s.Retired && flow.Leaving(s.Slug).Any(t => t.Inbox && open.Contains(t.Slug))).Select(s => s.Slug).ToList();   // SCRUM-1250 (E4)
            var mine = tasks.Where(t => t.Module == module && t.Model == model).Select(t => t.Record).Distinct().ToList();
            var first = await RowsAsync(db, type, flow, roleStatuses, mine, selected, roles, userName, 0, ct);
            if (first.Count == 0) continue;
            if (!titles.TryGetValue(module, out var title))
            {
                var node = (await store.GetPublishedAsync(SlugKinds.Module, module, "core", ct))?.TitleJson is { } json ? JsonNode.Parse(json) : null;
                title = titles[module] = node is JsonObject o ? (EntityJson.Str(o["en"]), EntityJson.Str(o["fa"])) : (EntityJson.Str(node), EntityJson.Str(node));
            }
            // SCRUM-1250 (E5): the conditions read user.employee and user.discipline too; read once per request, and only when a condition names them
            if (flowUser is null && flow.Transitions.Any(t => t.Inbox && (FlowUser.Needs(t.Condition) || FlowUser.Needs(t.Deny)))) flowUser = await FlowUser.OfAsync(db, userName, roles, ct, actor, true);
            var conditionUser = flowUser ?? FlowUser.Of(userName, roles);
            // SCRUM-1350: the steps the actor already took, one read per flow whose rules name them
            var taken = actor is { } taker && flow.Transitions.Any(t => t.Inbox && FlowUser.Whens(t.Deny).Any(FlowUser.NeedsSteps)) ? await FlowUser.StepsAsync(db, type, taker, null, ct) : null;
            var (listed, cut) = await CollectAsync(async page => page == 0 ? first : await RowsAsync(db, type, flow, roleStatuses, mine, selected, roles, userName, page, ct), rows => Items(type, flow, rows, open, actor,
                (t, record) => Holds(t, record, taken is not null && ModelFlowActors.Employee(record.GetValueOrDefault("id")) is { } id && taken.TryGetValue(id, out var steps) ? conditionUser with { Steps = steps } : conditionUser),
                title.En, title.Fa, DateTime.Now));
            items.AddRange(listed);
            if (cut) services.GetService<ILoggerFactory>()?.CreateLogger(typeof(ModelInbox)).LogWarning("The inbox of {Model} stopped after {Rows} open tasks; older ones are not listed.", type.Key, MaxPages * MaxPerModel);
        }
        return items;
    }
}

/// <summary>
/// SCRUM-1303 (C3): the source of MyWork that lists the tasks of model flows (<see cref="ModelInbox"/>). The user name (row access, conditions) comes from <see cref="ICurrentUserContext"/>
/// (ruling 5); the employee and roles are the ones MyWork passes. The module's title (fa, en) labels the rows, as a model module has no resx key.
/// </summary>
public sealed class ModelInboxSource(IServiceProvider services, ICurrentUserContext user) : IMyWorkSource
{
    public async Task<IReadOnlyList<MyApprovalItemDto>> PendingAsync(int employeeId, IReadOnlyList<string> roles, CancellationToken ct)
    {
        var flows = await FlowPlace.AllAsync(services, ct);
        var userName = user.UserId is { } userId
            ? await services.GetRequiredService<PEMSDbContext>().Users.Where(u => u.Id == userId).Select(u => u.UserName).FirstOrDefaultAsync(ct) : null;
        return await ModelInbox.PendingAsync(services, flows, employeeId, roles, userName, ct);
    }
}
