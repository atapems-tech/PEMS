using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Work;

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module work: the operations of the area MeetingInspection, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-707, 728: the meeting attendees and action items and the inspection controllers over their services (the meetings are the models tasks.meeting and tasks.attendee, SCRUM-1250 wave 2g: their attendees and action items are record sources).
/// Contract: inspections (SCRUM-707) as operations: the fleet inspection list, a new inspection record (service attribute) and the one-click work request raised from an inspection that is out of its limits. Same services as the old controllers. 
/// </summary>
public sealed class MeetingInspectionFunctions(IInspectionService inspections, IWorkRequestService workRequests, PEMSDbContext context)
{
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
