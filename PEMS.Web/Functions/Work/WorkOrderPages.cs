using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Work;

/// <summary>The answer of the new work order command: <c>NewId</c> opens the new work order (redirect with {result}).</summary>
public sealed record WorkOrderCreateAnswer(bool Success, string? Error, int NewId);

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the operations of the area WorkOrderPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-831: the work order list, its counters and the new work order of WorkOrderController as operations over the same tables and lifecycle service (see WorkOrderPagesFunctions).
/// Contract: SCRUM-831: the list of WorkOrderController.Index (all active work orders, and the ones assigned to me), its counters and the new work order (Create) as operations over the same tables and the governed lifecycle (numbering, snapshot of the disciplines, workflow instance in one transaction). The details page stays on the controller for now.
/// </summary>
public sealed class WorkOrderPagesFunctions(PEMSDbContext context, ICurrentUserService currentUser, IWorkOrderLifecycleService lifecycle, INumberingService numbering)
{

    private static readonly string[] ValidWorkOrderTypes = { "Preventive", "Corrective", "Emergency", "Predictive" };
    private static readonly string[] ValidPriorities = { "Low", "Medium", "High", "Critical" };

    private async Task<int?> EmployeeIdAsync()
        => currentUser.UserId.HasValue ? await context.Users.Where(u => u.Id == currentUser.UserId.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync() : null;

    [PEMS.Application.Common.PemsOperation("WorkOrderPage", "Create", "WorkOrder.Create")]
    public async Task<WorkOrderCreateAnswer> CreateAsync(int equipmentId, string workOrderType, string priority, string? description = null)
    {
        // the same checks, with the same canonical values as the form offers
        if (equipmentId <= 0 || !await context.Equipments.AnyAsync(x => x.EquipmentId == equipmentId && x.IsActive))
            return new(false, "تجهیز انتخاب‌شده نامعتبره.", 0);
        workOrderType = workOrderType?.Trim() ?? string.Empty;
        priority = priority?.Trim() ?? string.Empty;
        if (!ValidWorkOrderTypes.Contains(workOrderType, StringComparer.Ordinal)) return new(false, "نوع WorkOrder نامعتبره.", 0);
        if (!ValidPriorities.Contains(priority, StringComparer.Ordinal)) return new(false, "اولویت نامعتبره.", 0);

        // a new work order is always governed: snapshot of the disciplines and the lifecycle instance with an explicit binding, in one transaction; the number comes from the numbering service
        var workOrderNumber = await numbering.GetNextNumberAsync("WorkOrder");
        var (created, error, newId) = await lifecycle.CreateGovernedAsync(new WorkOrderCreateRequest
        {
            WorkOrderNumber = workOrderNumber, EquipmentId = equipmentId, WorkOrderType = workOrderType, Priority = priority, Description = description
        }, new WorkOrderActor(await EmployeeIdAsync(), currentUser.Roles));
        return created && newId.HasValue ? new(true, null, newId.Value) : new(false, error, 0);
    }

    // SCRUM-1350: the list, my work orders and the counters are record sources of the model work.work-order (the operations List, Mine and Counts are deleted)
    // SCRUM-1250 (ERP round 1, job e08): the scheduled and the unscheduled work orders of the maintenance calendar are the entity grids maintenance-calendar-items and
    // maintenance-calendar-unscheduled of the screen core.maintenance-calendar (the operations CalendarItems and CalendarUnscheduled and CmmsCalendarService are deleted)

    /// <summary>The move of a calendar card to another day: the planned start moves to that day at the same time of day and the duration stays; the lifecycle service checks stage, rights and discipline.</summary>
    [PEMS.Application.Common.PemsOperation("WorkOrderPage", "MoveDay", "WorkOrder.View")]
    public async Task<(bool Success, string? Error)> MoveDayAsync(int id, DateTime date)
    {
        var wo = await context.WorkOrders.AsNoTracking().Where(x => x.WorkOrderId == id).Select(x => new { x.PlannedStart, x.PlannedFinish }).FirstOrDefaultAsync();
        if (wo?.PlannedStart is not { } start || wo.PlannedFinish is not { } finish) return (false, "Not found");
        var newStart = date.Date + start.TimeOfDay;
        return await lifecycle.ScheduleWorkOrderAsync(id, newStart, newStart + (finish - start), new WorkOrderActor(await EmployeeIdAsync(), currentUser.Roles));
    }
}
