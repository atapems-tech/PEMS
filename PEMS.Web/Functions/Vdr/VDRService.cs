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

    public async Task<VDRItemDto?> GetByIdAsync(int id)
    {
        var item = await _context.VDRItems
            .Include(x => x.Project)
            .Include(x => x.Vendor)
            .Include(x => x.Po)
            .Include(x => x.Equipment)
            .Include(x => x.Submissions)
                .ThenInclude(x => x.Attachment)
            .Include(x => x.Submissions)
                .ThenInclude(x => x.CommentSheetAttachment)
            .Include(x => x.Submissions)
                .ThenInclude(x => x.ReplySheetAttachment)
            .FirstOrDefaultAsync(x => x.DocumentId == id);

        if (item == null) return null;
        var dto = MapToDto(item);
        if (item.IsOnHold)
        {
            // SCRUM-559: the open hold shown in the banner
            var hold = await _context.DocumentHolds.AsNoTracking().Where(h => h.DocumentId == id && h.ReleaseDate == null)
                .OrderByDescending(h => h.HoldDate).Select(h => new { h.Reason, h.HoldDate }).FirstOrDefaultAsync();
            dto.HoldReason = hold?.Reason;
            dto.HoldDate = hold?.HoldDate;
        }
        return dto;
    }

    // ==============================================================================
    // AddSubmissionAsync قبلاً این‌جا بود - طبق ممیزی حذف شد چون بدون RBAC و بدون بازبینی
    // موازی دیسیپلین، هرکسی می‌توانست مستقیم ReviewCategory (AP/RE/...) را ثبت کند. جایگزین:
    // PEMS.Persistence.Services.VdrWorkflowService (SubmitForReviewAsync/DisciplineRespondAsync/
    // LeadReviewAsync/ReturnToVendorAsync) که از موتور عمومی IWorkflowRuntime عبور می‌کند.
    // ==============================================================================

    public async Task<VDRDashboardDto> GetDashboardAsync(int? projectId = null)
    {
        var query = _context.VDRItems
            .Include(x => x.Vendor)
            .Include(x => x.Submissions)
                .ThenInclude(x => x.Attachment)
            .Include(x => x.Submissions)
                .ThenInclude(x => x.CommentSheetAttachment)
            .Include(x => x.Submissions)
                .ThenInclude(x => x.ReplySheetAttachment)
            .Where(x => x.IsActive)
            .AsQueryable();

        if (projectId.HasValue)
            query = query.Where(x => x.ProjectId == projectId.Value);

        var items = await query.ToListAsync();

        var dashboard = new VDRDashboardDto
        {
            TotalItems = items.Count,
            OverdueItems = items.Count(IsOverdue),
            SlaOverdueItems = items.Count(x => x.Submissions.Any(s => s.IsContractorCommentOverdue || s.IsVendorReturnOverdue)),
        };

        dashboard.OnTimePercentage = dashboard.TotalItems == 0
            ? 0
            : Math.Round(100.0 * items.Count(x => !IsOverdue(x)) / dashboard.TotalItems, 1);

        dashboard.TopDelayedVendors = items
            .GroupBy(x => x.Vendor?.Name ?? "Unknown")
            .Select(g =>
            {
                var delays = new List<double>();

                foreach (var x in g.Where(x => x.PlannedFirstIssueDate.HasValue))
                {
                    var firstSubmission = x.Submissions.OrderBy(s => s.RevisionNo).FirstOrDefault();

                    if (firstSubmission?.VendorActualIssuedDate != null)
                        delays.Add((firstSubmission.VendorActualIssuedDate.Value - x.PlannedFirstIssueDate!.Value).TotalDays);
                }

                return new VendorDelayDto
                {
                    VendorName = g.Key,
                    OverdueCount = g.Count(IsOverdue),
                    AverageDelayDays = delays.Any() ? Math.Round(delays.Average(), 1) : 0,
                    RiskLevel = g.First().Vendor?.RiskLevel ?? "Unknown"
                };
            })
            .OrderByDescending(x => x.OverdueCount)
            .Take(10)
            .ToList();

        return dashboard;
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

    private static VDRItemDto MapToDto(VDRItem item)
    {
        var orderedSubmissions = item.Submissions
            .OrderBy(s => s.RevisionNo)
            .ToList();

        var latest = orderedSubmissions.LastOrDefault();

        return new VDRItemDto
        {
            VDRItemId = item.DocumentId,
            SequenceNo = item.SequenceNo,
            ProjectId = item.ProjectId,
            ProjectName = item.Project?.ProjectName ?? "",
            DisciplineCodeRaw = item.DisciplineCodeRaw,
            IsMultiDiscipline = item.IsMultiDiscipline,
            MRNumber = item.MRNumber,
            VendorId = item.VendorId,
            VendorName = item.Vendor?.Name ?? "",
            EquipmentId = item.EquipmentId,
            EquipmentTagNumber = item.Equipment?.TagNumber,
            PoNumber = item.Po?.PoNumber,
            PackageDescription = item.PackageDescription,
            DocumentTypeCode = item.DocumentTypeCode,
            DocumentNumber = item.DocumentNumber,
            DocumentDescription = item.DocumentDescription,
            MaterialCode = item.MaterialCode,
            TypologyCode = item.TypologyCode,
            VendorFormatDocumentNumber = item.VendorFormatDocumentNumber,
            ResponsiblePartyCode = item.ResponsiblePartyCode,
            DocumentClass = item.DocumentClass,
            PlannedFirstIssueDate = item.PlannedFirstIssueDate,
            WorkflowStatus = item.WorkflowStatus,
            RevisionCount = orderedSubmissions.Count,
            LatestRevisionNo = latest?.RevisionNo,
            LatestReviewCategory = latest?.ReviewCategory,
            LatestVendorActualIssuedDate = latest?.VendorActualIssuedDate,
            IsOverdue = IsOverdue(item),
            IsActive = item.IsActive,
            IsOnHold = item.IsOnHold,

            Submissions = orderedSubmissions.Select(s => new VDRSubmissionDto
            {
                VDRSubmissionId = s.VDRSubmissionId,
                RevisionNo = s.RevisionNo,
                VendorTransmittalNo = s.VendorTransmittalNo,
                ClientTransmittalNo = s.ClientTransmittalNo,
                ClientTransmittalId = s.ClientTransmittalId,
                AttachmentId = s.AttachmentId,
                MainFilePath = s.Attachment?.FilePath,
                VendorActualIssuedDate = s.VendorActualIssuedDate,
                PurposeOfIssueCode = s.PurposeOfIssueCode,
                ClientCommentSheetNo = s.ClientCommentSheetNo,
                ClientCommentDate = s.ClientCommentDate,
                ReviewCategory = s.ReviewCategory,
                ReplySheetNo = s.ReplySheetNo,
                ReplySheetDate = s.ReplySheetDate,
                RequiresResubmission = s.RequiresResubmission,
                ContractorCommentDueDate = s.ContractorCommentDueDate,
                IsContractorCommentOverdue = s.IsContractorCommentOverdue,
                VendorReturnDueDate = s.VendorReturnDueDate,
                IsVendorReturnOverdue = s.IsVendorReturnOverdue,
                FtpUploadedDate = s.FtpUploadedDate,
                FtpRemotePath = s.FtpRemotePath,
                CommentSheetAttachmentId = s.CommentSheetAttachmentId,
                CommentSheetFileName = s.CommentSheetAttachment?.FileName,
                CommentSheetFilePath = s.CommentSheetAttachment?.FilePath,
                ReplySheetAttachmentId = s.ReplySheetAttachmentId,
                ReplySheetFileName = s.ReplySheetAttachment?.FileName,
                ReplySheetFilePath = s.ReplySheetAttachment?.FilePath
            }).ToList()
        };
    }
}
