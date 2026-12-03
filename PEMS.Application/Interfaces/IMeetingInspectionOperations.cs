namespace PEMS.Application.Interfaces;

public sealed record MeetingAttendeeRow(int Id, string Name, bool IsRequired, bool Attended);
public sealed record MeetingActionItemRow(int Id, string Title, string AssignedTo, DateTime? DueDate, string Priority, string Status, bool IsOverdue);
public sealed record InspectionRow(int InspectionRecordId, int EquipmentId, string TagNumber, string InspectionType, DateTime InspectionDate, string Inspector, decimal? MeasurementValue, string MeasurementUnit, decimal? LowerLimit, decimal? UpperLimit,
    string ConditionStatus, DateTime? NextInspectionDate, string DueStatus);

/// <summary>
/// Meeting attendees and action items (SCRUM-728) and inspections (SCRUM-707) as operations: the attendees of a meeting, its action items and a new one (tasks related to the meeting, over the task service, which notifies the assignee);
/// the fleet inspection list, a new inspection record (service attribute) and the one-click work request raised from an inspection that is out of its limits. Same services as the old controllers.
/// SCRUM-1100: the meeting list, head and writes run on the generic entity provider and handlers. The attendees stay an operation: the attendee name is the employee's name, shown to any signed-in user,
/// while the Employee entity is readable only by the organization roles (an entity lookup would hide it).
/// </summary>
public interface IMeetingInspectionOperations
{
    [PEMS.Application.Common.PemsOperation("Meeting", "Attendees")]
    Task<List<MeetingAttendeeRow>> MeetingAttendeesAsync(int id);

    [PEMS.Application.Common.PemsOperation("Meeting", "ActionItems")]
    Task<List<MeetingActionItemRow>> MeetingActionItemsAsync(int id);

    [PEMS.Application.Common.PemsOperation("Meeting", "AddActionItem")]
    Task<(bool Success, string? Error)> AddMeetingActionItemAsync(int meetingId, string title, int? assignedToEmployeeId = null, DateTime? dueDate = null);

    [PEMS.Application.Common.PemsOperation("Inspection", "Fleet", "Inspection.View")]
    Task<List<InspectionRow>> InspectionsAsync();

    [PEMS.Application.Common.PemsOperation("Inspection", "RaiseWorkRequest", "WorkRequest.Create")]
    Task<(bool Success, string? Error)> RaiseWorkRequestAsync(int? employeeId, int inspectionRecordId);
}
