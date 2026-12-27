using System.Data.Common;
using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>How a record enters its flow: the initial status, the first step and the history of it.</summary>
public static partial class ModelFlows
{
    /// <summary>A new record starts in the initial status, whatever was posted for the status field (unless the flow keeps a given start, <see cref="ModelFlow.StartGiven"/>).</summary>
    public static void SetInitial(ModelFlow flow, RecordType type, Dictionary<string, object?> row)
    {
        if (ModelFlow.StatusField(type) is { } field && StartOf(flow, row.GetValueOrDefault(field.Name)) is { } start) row[field.Name] = start.Slug;
    }

    /// <summary>SCRUM-1080: the status a new record starts in: the given one when the flow keeps it and knows it, else the initial one.</summary>
    public static FlowStatus? StartOf(ModelFlow flow, object? given)
        => flow.StartGiven && flow.Status(given as string) is { Retired: false } status ? status : flow.Initial;

    /// <summary>
    /// The start of a new record <paramref name="row"/> (its <c>id</c> given) in the history (no transition, from nothing to the initial status); SCRUM-1287: its employee is the flow's initiator.
    /// SCRUM-1304: then the record enters the initial status (<see cref="EnterAsync"/>); a refusal (a Failed resolution) is returned and the caller undoes the create.
    /// </summary>
    public static async Task<ActionOutcome?> StartedAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, Dictionary<string, object?> row, ActionInvocation invocation,
        CancellationToken ct)
    {
        if (StartOf(flow, ModelFlow.StatusField(type) is { } startField ? row.GetValueOrDefault(startField.Name) : null) is not { } initial) return null;
        var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        var initiator = await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct);
        // SCRUM-1250 (wave 2, P17): a record with a scope starts in the status row its create picked; it gets no task
        if (ModelFlowRows.Of(flow, row) is { } rows)
        {
            if (RecordLookups.Id(row.GetValueOrDefault(Str(rows["field"]) ?? "")) is { } first)
                await WriteHistoryAsync(db, type, id, null, null, ModelFlowRows.StatusSlug(first), null, null, invocation.UserName, initiator, ct);
            return null;
        }
        await WriteHistoryAsync(db, type, id, null, null, initial.Slug, null, null, invocation.UserName, initiator, ct);
        return await EnterAsync(services, db, flow, type, row, null, initial.Slug, initiator, invocation, ct);
    }

    /// <summary>
    /// SCRUM-1304: the record <paramref name="row"/> enters <paramref name="status"/>, leaving <paramref name="left"/> (null on create), with <paramref name="initiator"/> the flow initiator's
    /// employee (<see cref="ModelFlowActors.EnterAsync"/>): the task of the status left is closed, the new status gets its task, and a responsible status its candidates or its skip.
    /// Runs in the caller's transaction; a refusal means the caller undoes everything.
    /// </summary>
    public static async Task<ActionOutcome?> EnterAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, Dictionary<string, object?> row, string? left, string status,
        int? initiator, ActionInvocation invocation, CancellationToken ct, FlowTransition? by = null, int? also = null)
        => await ModelFlowActors.EnterAsync(flow, left, status, new FlowEntry(services, db, type, row, ModelFlow.StatusField(type)!, initiator, invocation) { Flow = flow, Also = also }, ct)
            ?? await ModelFlowRouting.SettledAsync(services, db, flow, type, row, left, by, invocation, ct);   // SCRUM-1069: the enter effects of the status it settled in

    /// <summary>SCRUM-1399: starts the flow <paramref name="type"/> is read for beside the record (<see cref="FlowPlace"/>), or starts it again after its end; the refusal, or null.</summary>
    public static async Task<ActionOutcome?> StartBesideAsync(IServiceProvider services, RecordType type, int id, ActionInvocation invocation, CancellationToken ct)
    {
        if (type.Beside is null || await ForAsync(services, type, ct) is not { } flow) return NotSetUp();
        var db = services.GetRequiredService<PEMSDbContext>();
        return await RecordTransaction.RunAsync<ActionOutcome?>(db, async () =>
        {
            await FlowPlace.HoldAsync(db, type, id, ct);
            if (await FlowPlace.RowAsync(db, type, id, ct) is not { } row) return type.NotFound();
            var ended = row.GetValueOrDefault(FlowPlace.Name) as string;
            if (!flow.Idle(ended)) return ActionOutcome.Refused(Msg("The workflow of this record is already running.", "گردش‌کار این رکورد در جریان است."));
            row[FlowPlace.Name] = null;
            if (ended is not null) await new FlowEntry(services, db, type, row, FlowPlace.Field, null, invocation).CloseAsync(ended, ct);
            return await StartedAsync(services, db, flow, type, row, invocation, ct);
        }, refused => refused is null, ct);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B12): takes <paramref name="transitionSlug"/> on the record as the system (a timer): no role, permission or candidate check, the move, effects, history and entry in one
    /// transaction, from the status the record is in. Not taken (refused) when the record is gone or the step does not leave its status any more.
    /// </summary>
    public static Task<ActionOutcome> TakeAsSystemAsync(IServiceProvider services, RecordType type, int id, string transitionSlug, CancellationToken ct)
        => TakeUnaskedAsync(services, type, id, transitionSlug, null, new ActionInvocation(new Dictionary<string, string?>(), "fa", [], ModelFlowTimers.SystemUser), ct);

    /// <summary>SCRUM-1399: the same in the name of the user of <paramref name="invocation"/>, for a caller that asked its own right (<see cref="WorkflowCancelAction"/>).</summary>
    public static async Task<ActionOutcome> TakeUnaskedAsync(IServiceProvider services, RecordType type, int id, string transitionSlug, string? comment, ActionInvocation invocation, CancellationToken ct)
    {
        if (await ForAsync(services, type, ct) is not { } flow || ModelFlow.StatusField(type) is not { } field) return NotSetUp();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await FlowPlace.RowAsync(db, type, id, ct) is not { } row) return type.NotFound();
        var stored = row.GetValueOrDefault(field.Name) as string;
        var current = flow.At(type, stored);
        if (flow.Leaving(current, transitionSlug) is not { } transition)
            return ActionOutcome.Refused(RefusalTexts.NotAvailable);
        var initiator = flow.Statuses.Any(s => s.Responsible) ? await ModelFlowActors.InitiatorAsync(db, flow, type, id, ct) : null;
        var actor = await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct);
        var move = new FlowMove(new FlowRecord(services, db, type, id, row, field, invocation), flow, stored, current, comment, actor, initiator);
        return await RecordTransaction.RunAsync(db, () => TakeAsync(move, transition, ct), ct);
    }
}
