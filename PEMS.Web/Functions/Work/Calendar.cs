using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Work;

public sealed record CalendarWorkRow(int WorkOrderId, string WorkOrderNumber, string Equipment, string Description, string WorkOrderType, string Status, DateTime PlannedStart, DateTime PlannedFinish, string Team, string Conflict);

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the operations of the area Calendar, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-721: the My Work day list of the former MaintenanceCalendarController (same service, same order); a user without an employee sees an empty list.
/// Contract: SCRUM-721: the "My Work" day list of the maintenance calendar as a read operation (the planned work of the current user's employee on a day, default today). The drag and drop of the calendar reschedules through the existing action definition work-order-set-schedule (the same domain operation and the same phase access of the work order as the work order page), so no separate operation exists for it. The month, week and day grid is the page definition maintenance-calendar (SCRUM-818); the MaintenanceCalendarController is gone.
/// </summary>
public sealed class CalendarFunctions(ICmmsCalendarService calendar)
{

    [PEMS.Application.Common.PemsOperation("CalendarPage", "MyWork", "WorkOrder.View")]
    public async Task<List<CalendarWorkRow>> MyWorkAsync(int? employeeId, DateTime? date = null)
    {
        if (employeeId is not int employee) return [];
        var items = await calendar.GetMyWorkAsync(employee, (date ?? DateTime.Today).Date);
        return items.OrderBy(x => x.PlannedStart)
            .Select(x => new CalendarWorkRow(x.WorkOrderId, x.WorkOrderNumber, x.EquipmentTagNumber ?? "", x.EquipmentDescription ?? "", x.WorkOrderType, x.Status, x.PlannedStart, x.PlannedFinish, x.AssignedTeamName ?? "",
                x.HasEmployeeConflict ? "!" : "")).ToList();
    }
}
