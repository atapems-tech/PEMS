using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Work;

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module work: the operations of the area Finding, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-699: what FindingController did (it used the context inline), as operations; every rule and message is kept.
/// Contract: The findings of equipment condition (SCRUM-699) as an operation: raising one work request from a finding through the real work request service (the priority comes from the configured condition to priority mapping, default Medium; the finding is linked and the work request records its source). Since SCRUM-1083 (Robust DEC) the list (entity grid with the equipment, mode and cause labels and the computed source), the mode and cause choices and closing a finding run on the generic entity providers and <c>entity.update</c>, and recording a finding from a condition reading or an inspection on <c>entity.create</c> with copyFrom steps (the condition is copied from the frozen evaluation of the reading, never recomputed).
/// </summary>
public sealed class FindingFunctions(PEMSDbContext context, IWorkRequestService workRequests)
{
    [PEMS.Application.Common.PemsOperation("Finding", "RaiseWorkRequest", "WorkRequest.Create")]
    public async Task<(bool Success, string? Error)> RaiseWorkRequestAsync(int? employeeId, int findingId)
    {
        var finding = await context.Findings.FirstOrDefaultAsync(x => x.FindingId == findingId);
        if (finding is null) return (false, "NotFound");
        if (finding.WorkRequestId.HasValue) return (false, "این یافته از قبل به یک Work Request متصل است.");
        if (employeeId is not int emp) return (false, "کارمند مرتبط با این کاربر پیدا نشد.");
        // the priority is the configured condition mapping (no hard-coded Critical = urgent); Medium only when nothing is configured
        var mapping = await context.ConditionPriorityMappings.FirstOrDefaultAsync(x => x.Condition == finding.Condition && x.IsActive);
        var title = $"Finding - {finding.Condition} - Equipment #{finding.EquipmentId}";
        var reported = $"یافته ({finding.Condition}) در تاریخ {finding.ObservedAt:yyyy-MM-dd}: {finding.Description}";
        var (success, error, workRequestId) = await workRequests.CreateAsync(title, reported, emp, finding.EquipmentId, null, null, reported, mapping?.Priority ?? "Medium", null);
        if (!success || !workRequestId.HasValue) return (false, error);
        finding.WorkRequestId = workRequestId.Value;
        finding.Status = "Linked";
        var workRequest = await context.WorkRequests.FirstOrDefaultAsync(x => x.WorkRequestId == workRequestId.Value);
        if (workRequest is not null) { workRequest.SourceType = "Finding"; workRequest.SourceIdentifier = $"Finding#{finding.FindingId}"; }
        await context.SaveChangesAsync();
        return (true, null);
    }
}
