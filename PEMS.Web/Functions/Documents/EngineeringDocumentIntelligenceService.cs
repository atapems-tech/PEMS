using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Documents;

/// <summary>
/// پیاده‌سازی جریان Document Intelligence: از پیشنهادهای AI (Draft) تا تایید انسانی و نوشتن
/// نهایی روی EngineeringDocument - دقیقاً همان الگوی «بازبینی قبل از ذخیره‌ی نهایی» که در VDR
/// و AI Extraction استفاده شد.
/// </summary>
public class EngineeringDocumentIntelligenceService : IEngineeringDocumentIntelligenceService
{
    private readonly PEMSDbContext _context;
    private readonly IVendorService _vendorService;
    private readonly IRecordRows _rows;
    private readonly IRecordCreator _creator;
    private const string CommentModel = "vdr.comment";   // SCRUM-1250 (wave 2g): the comment rows are the model, its table is the one the entity had

    private static readonly string[] StageOrder =
    {
        "Uploaded", "AIProcessing", "Classified", "DisciplineAssigned",
        "UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase"
    };

    public EngineeringDocumentIntelligenceService(PEMSDbContext context, IVendorService vendorService, IRecordRows rows, IRecordCreator creator)
    {
        _context = context;
        _vendorService = vendorService;
        _rows = rows;
        _creator = creator;
    }

    public async Task<DocumentIntelligenceDashboardDto> GetDashboardAsync()
    {
        var documents = await _context.EngineeringDocuments.Where(x => x.IsActive).ToListAsync();

        return new DocumentIntelligenceDashboardDto
        {
            TotalDocuments = documents.Count,
            ByStage = documents.GroupBy(x => x.AIWorkflowStage).ToDictionary(g => g.Key, g => g.Count()),
            PendingClassificationReview = await _context.AIDocumentClassifications.CountAsync(x => x.ReviewStatus == "Draft"),
            PendingTagLinkReview = await _context.DocumentTagLinks.CountAsync(x => x.IsAIProposed && x.ReviewStatus == "Draft"),
            OpenComments = await _rows.CountAsync(CommentModel, new JsonObject { ["action-status"] = new JsonObject { ["notIn"] = new JsonArray("Closed", "NoActionRequired") } })
        };
    }

    public async Task<List<DocumentIntelligenceDetailDto>> GetPendingReviewAsync()
    {
        var documentIds = await _context.AIDocumentClassifications
            .Where(x => x.ReviewStatus == "Draft" && x.DocumentId.HasValue)
            .Select(x => x.DocumentId!.Value)
            .Distinct()
            .ToListAsync();

        var result = new List<DocumentIntelligenceDetailDto>();

        foreach (var id in documentIds)
        {
            var detail = await GetDetailAsync(id);
            if (detail != null) result.Add(detail);
        }

        return result;
    }

    public async Task<DocumentIntelligenceDetailDto?> GetDetailAsync(int documentId)
    {
        var document = await _context.EngineeringDocuments.FirstOrDefaultAsync(x => x.DocumentId == documentId);
        if (document == null) return null;

        var classifications = await _context.AIDocumentClassifications
            .Where(x => x.DocumentId == documentId)
            .OrderByDescending(x => x.CreatedDate)
            .ToListAsync();

        var tagLinks = await _context.DocumentTagLinks
            .Include(x => x.EquipmentTag)
            .Where(x => x.DocumentId == documentId)
            .ToListAsync();

        var comments = await _rows.RowsAsync(CommentModel, ["comment-text", "raised-by", "created-at", "action-status", "response-text", "response-date"], new JsonObject { ["vdr-item"] = documentId }, "-created-at");

        var aiProcessingStatus = await _context.DocumentAttachments
            .Where(x => x.DocumentId == documentId)
            .OrderByDescending(x => x.AIProcessedDate)
            .Select(x => x.AIStatus)
            .FirstOrDefaultAsync();

        return new DocumentIntelligenceDetailDto
        {
            DocumentId = document.DocumentId,
            DocumentNo = document.DocumentNo,
            Title = document.Title,
            AIWorkflowStage = document.AIWorkflowStage,
            Status = document.Status,
            AIProcessingStatus = aiProcessingStatus,

            Classifications = classifications.Select(c => new AIDocumentClassificationDto
            {
                AIDocumentClassificationId = c.AIDocumentClassificationId,
                DocumentId = (int)c.DocumentId,
                AttachmentId = c.AttachmentId,
                PredictedDocumentType = c.PredictedDocumentType,
                PredictedDisciplineCode = c.PredictedDisciplineCode,
                PredictedRevisionNo = c.PredictedRevisionNo,
                PredictedIssuePurpose = c.PredictedIssuePurpose,
                PredictedVendorName = c.PredictedVendorName,
                PredictedMRNumber = c.PredictedMRNumber,
                ConfidenceScore = c.ConfidenceScore,
                ReviewStatus = c.ReviewStatus
            }).ToList(),

            TagLinks = tagLinks.Select(t => new EngineeringDocumentTagLinkDto
            {
                EngineeringDocumentTagLinkId = t.DocumentTagLinkId,
                EquipmentTagId = t.EquipmentTagId,
                TagNumber = t.EquipmentTag?.TagNumber ?? "",
                IsAIProposed = t.IsAIProposed,
                ReviewStatus = t.ReviewStatus,
                Confidence = t.Confidence
            }).ToList(),

            Comments = comments.Select(c => new EngineeringDocumentCommentDto
            {
                EngineeringDocumentCommentId = Convert.ToInt32(c["id"], System.Globalization.CultureInfo.InvariantCulture),
                CommentText = Convert.ToString(c["comment-text"]) ?? "",
                RaisedByName = c["raised-by"] as string,
                RaisedDate = c["created-at"] as DateTime? ?? default,
                ActionStatus = Convert.ToString(c["action-status"]) ?? "",
                ResponseText = c["response-text"] as string,
                ResponseDate = c["response-date"] as DateTime?
            }).ToList()
        };
    }

    public async Task ApproveClassificationAsync(int classificationId, bool applyDiscipline, bool applyVendor,
        bool applyMR, bool applyRevision, bool applyIssuePurpose, int? reviewedById = null)
    {
        var classification = await _context.AIDocumentClassifications
            .FirstOrDefaultAsync(x => x.AIDocumentClassificationId == classificationId);

        if (classification == null) throw new Exception("رکورد Classification یافت نشد");

        var document = await _context.EngineeringDocuments
            .FirstOrDefaultAsync(x => x.DocumentId == classification.DocumentId);

        if (document == null) throw new Exception("مدرک مرتبط یافت نشد");

        if (applyDiscipline && !string.IsNullOrWhiteSpace(classification.PredictedDisciplineCode))
        {
            var discipline = await _context.Disciplines
                .FirstOrDefaultAsync(x => x.Code.ToLower() == classification.PredictedDisciplineCode!.ToLower()
                    || x.Name.ToLower() == classification.PredictedDisciplineCode!.ToLower());

            if (discipline != null)
                document.DisciplineId = discipline.DisciplineId;
        }

        if (applyVendor && !string.IsNullOrWhiteSpace(classification.PredictedVendorName))
        {
            document.VendorId = await _vendorService.FindOrCreateByNameAsync(classification.PredictedVendorName!);
        }

        if (applyMR && !string.IsNullOrWhiteSpace(classification.PredictedMRNumber))
        {
            var mr = await _context.MaterialRequisitions
                .FirstOrDefaultAsync(x => x.MRNumber == classification.PredictedMRNumber);

            if (mr != null)
                document.RelatedMRId = mr.MRId;
        }

        if (applyRevision && !string.IsNullOrWhiteSpace(classification.PredictedRevisionNo))
            document.RevisionNo = classification.PredictedRevisionNo!;

        if (applyIssuePurpose && !string.IsNullOrWhiteSpace(classification.PredictedIssuePurpose))
            document.IssuePurpose = classification.PredictedIssuePurpose;

        if (!string.IsNullOrWhiteSpace(classification.PredictedDocumentType))
            document.DocumentType = classification.PredictedDocumentType;

        classification.ReviewStatus = "Approved";
        classification.ReviewedById = reviewedById;
        classification.ReviewedDate = DateTime.Now;

        document.AIWorkflowStage = "DisciplineAssigned";
        document.ModifiedDate = DateTime.Now;

        await _context.SaveChangesAsync();
    }

    public async Task RejectClassificationAsync(int classificationId, int? reviewedById = null)
    {
        var classification = await _context.AIDocumentClassifications
            .FirstOrDefaultAsync(x => x.AIDocumentClassificationId == classificationId);

        if (classification == null) return;

        classification.ReviewStatus = "Rejected";
        classification.ReviewedById = reviewedById;
        classification.ReviewedDate = DateTime.Now;

        await _context.SaveChangesAsync();
    }

    public async Task ApproveTagLinkAsync(int tagLinkId, int? reviewedById = null)
    {
        var link = await _context.DocumentTagLinks.FirstOrDefaultAsync(x => x.DocumentTagLinkId == tagLinkId);
        if (link == null) return;

        link.ReviewStatus = "Approved";
        await _context.SaveChangesAsync();
    }

    public async Task RejectTagLinkAsync(int tagLinkId, int? reviewedById = null)
    {
        var link = await _context.DocumentTagLinks.FirstOrDefaultAsync(x => x.DocumentTagLinkId == tagLinkId);
        if (link == null) return;

        link.ReviewStatus = "Rejected";
        await _context.SaveChangesAsync();
    }

    public async Task AdvanceStageAsync(int documentId, string newStage)
    {
        if (!StageOrder.Contains(newStage))
            throw new Exception($"مرحله‌ی نامعتبر: {newStage}");

        var document = await _context.EngineeringDocuments.FirstOrDefaultAsync(x => x.DocumentId == documentId);
        if (document == null) throw new Exception("مدرک یافت نشد");

        // طبق «PEMS EDMS Phase 4 Audit» یافته P4-03: AIWorkflowStage خط‌سیر جداگانه‌ی
        // Intake/Classification است (Uploaded→...→Approved→KnowledgeBase یعنی «طبقه‌بندی AI
        // تایید شد»)، نه گردش‌کار رسمی مهندسی (Draft→Submitted→Checked→Approved→Issued که فقط
        // DocumentWorkflowService/IWorkflowRuntime کنترل می‌کند). قبلاً وقتی این خط‌سیر به
        // "Approved" می‌رسید، مستقیماً Document.Status هم بدون عبور از Submit/Check، بدون بررسی
        // محدوده‌ی دیسیپلین و بدون بررسی SoD بازنویسی می‌شد - یک مسیر دوم و ناسازگار برای همان
        // فیلد. این‌جا فقط AIWorkflowStage (خط‌سیر AI) تغییر می‌کند؛ Document.Status هرگز از
        // این مسیر دست‌نخورده نمی‌ماند.
        document.AIWorkflowStage = newStage;
        document.ModifiedDate = DateTime.Now;

        await _context.SaveChangesAsync();
    }

    public async Task<int> AddCommentAsync(int documentId, string commentText, string? raisedByName)
    {
        var created = await _creator.CreateAsync(CommentModel, new Dictionary<string, object?>
        {
            ["vdr-item"] = documentId, ["comment-text"] = commentText, ["raised-by"] = raisedByName, ["action-status"] = "OpenComment",
        });
        if (created.Id is not { } id) throw new InvalidOperationException(created.Refusal ?? "The comment was not written.");

        var document = await _context.EngineeringDocuments.FirstOrDefaultAsync(x => x.DocumentId == documentId);
        if (document != null && document.AIWorkflowStage != "CommentOpen")
        {
            document.AIWorkflowStage = "CommentOpen";
            await _context.SaveChangesAsync();
        }

        return id;
    }

    public async Task SetCommentActionStatusAsync(int commentId, string actionStatus)
    {
        // closed-date is the model's own formula: set when the status is Closed
        if (await _rows.UpdateAsync(CommentModel, commentId, new Dictionary<string, object?> { ["action-status"] = actionStatus }) is { } refusal) throw new InvalidOperationException(refusal);
    }

    public async Task RecordCommentResponseAsync(int commentId, string responseText)
    {
        var comment = (await _rows.RowsAsync(CommentModel, ["action-status"], new JsonObject { ["id"] = commentId })).FirstOrDefault();
        if (comment == null) return;

        // the response date is the model's own formula (set once there is a response text)
        var changes = new Dictionary<string, object?> { ["response-text"] = responseText };
        if (comment["action-status"] as string is "OpenComment" or "ResponsePending") changes["action-status"] = "Verified";
        if (await _rows.UpdateAsync(CommentModel, commentId, changes) is { } refusal) throw new InvalidOperationException(refusal);
    }
}
