using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Work;

public sealed record MeetingAttendeeRow(int Id, string Name, bool IsRequired, bool Attended);
public sealed record MeetingActionItemRow(int Id, string Title, string AssignedTo, DateTime? DueDate, string Priority, string Status, bool IsOverdue);

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module work: the operations of the area MeetingInspection, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-707, 728: the meeting attendees and action items and the inspection controllers over their services (SCRUM-1100: the rest of the meetings is generic entity definitions).
/// Contract: Meeting attendees and action items (SCRUM-728) and inspections (SCRUM-707) as operations: the attendees of a meeting, its action items and a new one (tasks related to the meeting, over the task service, which notifies the assignee); the fleet inspection list, a new inspection record (service attribute) and the one-click work request raised from an inspection that is out of its limits. Same services as the old controllers. SCRUM-1100: the meeting list, head and writes run on the generic entity provider and handlers. The attendees stay an operation: the attendee name is the employee's name, shown to any signed-in user, while the Employee entity is readable only by the organization roles (an entity lookup would hide it).
/// </summary>
public sealed class MeetingInspectionFunctions(ITaskService tasks, IInspectionService inspections, IWorkRequestService workRequests, PEMSDbContext context, ICurrentUserService currentUser)
{
    // the attendees of the meeting, named as the meeting detail named them: the employee's full name, else the external name, else "-"
    [PEMS.Application.Common.PemsOperation("Meeting", "Attendees")]
    public async Task<List<MeetingAttendeeRow>> MeetingAttendeesAsync(int id)
    {
        if (!await context.Meetings.AnyAsync(x => x.MeetingId == id)) return [];
        return (await context.MeetingAttendees.AsNoTracking().Include(x => x.Employee).Where(x => x.MeetingId == id).ToListAsync())
            .Select(a => new MeetingAttendeeRow(a.MeetingAttendeeId, a.Employee != null ? a.Employee.FirstName + " " + a.Employee.LastName : a.ExternalName ?? "-", a.IsRequired, a.Attended)).ToList();
    }

    // the tasks related to the meeting (the same read the meeting detail used: active, newest first, with the assignee's name and the overdue flag)
    [PEMS.Application.Common.PemsOperation("Meeting", "ActionItems")]
    public async Task<List<MeetingActionItemRow>> MeetingActionItemsAsync(int id) => (await tasks.GetForRelatedAsync("Meeting", id))
        .Select(t => new MeetingActionItemRow(t.TaskItemId, t.Title, t.AssignedToEmployeeName ?? "", t.DueDate, t.Priority, t.Status, t.IsOverdue)).ToList();

    [PEMS.Application.Common.PemsOperation("Meeting", "AddActionItem")]
    public async Task<(bool Success, string? Error)> AddMeetingActionItemAsync(int meetingId, string title, int? assignedToEmployeeId = null, DateTime? dueDate = null)
    {
        await tasks.CreateAsync(title, null, assignedToEmployeeId, dueDate, "Normal", "Meeting", meetingId, currentUser.UserId, currentUser.FullName);
        return (true, null);
    }

    // Alert to work request: a one-click human action over the real work request service, never silent
    [PEMS.Application.Common.PemsOperation("Inspection", "RaiseWorkRequest", "WorkRequest.Create")]
    public async Task<(bool Success, string? Error)> RaiseWorkRequestAsync(int? employeeId, int inspectionRecordId)
    {
        var record = await context.InspectionRecords.FirstOrDefaultAsync(x => x.InspectionRecordId == inspectionRecordId);
        if (record is null) return (false, "NotFound");
        if (employeeId is not int emp) return (false, "کارمند مرتبط با این کاربر پیدا نشد.");
        var condition = record.LowerLimit.HasValue && record.MeasurementValue < record.LowerLimit
            ? $"کمتر از حد مجاز ({record.MeasurementValue} {record.MeasurementUnit} < {record.LowerLimit} {record.MeasurementUnit})"
            : $"بیشتر از حد مجاز ({record.MeasurementValue} {record.MeasurementUnit} > {record.UpperLimit} {record.MeasurementUnit})";
        var title = $"Inspection Alert - {record.InspectionType} - Equipment #{record.EquipmentId}";
        var reported = $"بازرسی {record.InspectionType} در تاریخ {record.InspectionDate:yyyy-MM-dd}: {condition}.";
        var (success, error, _) = await workRequests.CreateAsync(title, reported, emp, record.EquipmentId, null, null, reported, "High", null);
        return (success, error);
    }
}
