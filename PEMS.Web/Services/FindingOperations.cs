using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

/// <summary>SCRUM-699: what FindingController did (it used the context inline), as operations; every rule and message is kept.</summary>
public sealed class FindingOperations(PEMSDbContext context, IWorkRequestService workRequests) : IFindingOperations
{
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
