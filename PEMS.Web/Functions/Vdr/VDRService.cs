using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Vdr;

public class VDRService : IVDRService
{
    private readonly PEMSDbContext _context;

    public VDRService(PEMSDbContext context)
    {
        _context = context;
    }

    // =========================
    // Helpers
    // =========================

    public static bool IsOverdue(VDRItem item)
    {
        if (item.WorkflowStatus == "Closed") return false;
        if (item.PlannedFirstIssueDate == null) return false;

        var hasAnySubmission = item.Submissions.Any();

        return !hasAnySubmission && item.PlannedFirstIssueDate < DateTime.Now;
    }

    public static string ComputeWorkflowStatus(string? latestReviewCategory, DateTime? plannedDate)
    {
        if (string.IsNullOrWhiteSpace(latestReviewCategory))
            return "Submitted";

        // طبق رفع باگ ممیزی VDR: AC (Approved with Comments) یعنی می‌تواند ادامه دهد -
        // فقط CO (Comment/Revise & Resubmit) و RE (Rejected) واقعاً نیاز به ارسال مجدد دارند
        return latestReviewCategory switch
        {
            "AP" or "NC" or "AC" => "Closed",
            "CO" or "RE" => "PendingResubmission",
            _ => "UnderReview"
        };
    }
}
