using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Documents;

/// <summary>
/// پیاده‌سازی Comment Management روی جدول مشترک DocumentComment (طبق Enterprise Document
/// Core). طبق استاندارد واقعی Comment Sheet/Reply Sheet صنعت EPC (Technip/Saipem/Petrofac و
/// مشابه): هر کامنت شماره‌ی یکتای ترتیبی (C-001...) + دیسیپلین/Sheet/Zone/Category/Severity/
/// Required Action/Due Date دارد، و می‌تواند هم خودش هم پاسخش فایل پیوست داشته باشد. طبق
/// درخواست: مدارک مهندسی هم دقیقاً همین چرخه را دارند، نه فقط VDR.
/// </summary>
public class DocumentCommentService : IDocumentCommentService
{
    private const string Model = "vdr.comment";   // SCRUM-1250 (wave 2g): the comment rows are the model, its table is the one the entity had
    private readonly PEMSDbContext _context;
    private readonly IRecordRows _rows;
    private readonly IRecordCreator _creator;

    public DocumentCommentService(PEMSDbContext context, IRecordRows rows, IRecordCreator creator)
    {
        _context = context;
        _rows = rows;
        _creator = creator;
    }

    private static int? Id(object? value) => value is null ? null : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);

    public async Task<List<VDRCommentDto>> GetForDocumentAsync(int documentId)
    {
        var comments = await _rows.RowsAsync(Model, ["submission", "comment-no", "sheet", "zone", "reference", "comment-category", "comment-severity", "required-action", "due-date", "page-number", "pin-x", "pin-y",
            "comment-text", "raised-by", "created-at", "action-status", "attachment", "response-text", "response-date", "reply-attachment", "closed-by", "closed-date", "marks-revision-required", "triggered-revision"],
            new JsonObject { ["vdr-item"] = documentId }, "-created-at");

        var submissionIds = comments.Select(c => Id(c["submission"])).Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        var revisionNos = submissionIds.Count == 0 ? new Dictionary<int, int>()
            : (await _rows.RowsByAsync("vdr.submission", ["revision-no"], "id", submissionIds))
                .ToDictionary(r => Id(r["id"])!.Value, r => Id(r["revision-no"]) ?? 0);
        var attachmentIds = comments.SelectMany(c => new[] { Id(c["attachment"]), Id(c["reply-attachment"]) }).Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        var attachments = await _context.DocumentAttachments.AsNoTracking().Where(a => attachmentIds.Contains(a.AttachmentId)).Select(a => new { a.AttachmentId, a.FileName, a.FilePath }).ToDictionaryAsync(a => a.AttachmentId);
        var revisionIds = comments.Select(c => Id(c["triggered-revision"])).Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        var revisions = await _context.DocumentRevisions.AsNoTracking().Where(r => revisionIds.Contains(r.RevisionId)).ToDictionaryAsync(r => r.RevisionId, r => r.RevisionNo);

        return comments.Select(c =>
        {
            var submission = Id(c["submission"]);
            var attachment = Id(c["attachment"]) is { } a && attachments.TryGetValue(a, out var af) ? af : null;
            var reply = Id(c["reply-attachment"]) is { } r && attachments.TryGetValue(r, out var rf) ? rf : null;
            var triggered = Id(c["triggered-revision"]);
            return new VDRCommentDto
            {
                VDRCommentId = Id(c["id"])!.Value,
                VDRSubmissionId = submission ?? 0,
                RevisionNo = submission is { } s && revisionNos.TryGetValue(s, out var no) ? no : 0,
                CommentNo = Convert.ToString(c["comment-no"]) ?? "",
                Sheet = c["sheet"] as string,
                Zone = c["zone"] as string,
                Reference = c["reference"] as string,
                Category = c["comment-category"] as string,
                Severity = c["comment-severity"] as string,
                RequiredAction = c["required-action"] as string,
                DueDate = c["due-date"] as DateTime?,
                PageNumber = Id(c["page-number"]),
                PinX = c["pin-x"] is null ? null : Convert.ToDouble(c["pin-x"], System.Globalization.CultureInfo.InvariantCulture),
                PinY = c["pin-y"] is null ? null : Convert.ToDouble(c["pin-y"], System.Globalization.CultureInfo.InvariantCulture),
                CommentText = Convert.ToString(c["comment-text"]) ?? "",
                RaisedByName = c["raised-by"] as string,
                RaisedDate = c["created-at"] as DateTime? ?? default,
                ActionStatus = Convert.ToString(c["action-status"]) ?? "",
                AttachmentId = Id(c["attachment"]),
                AttachmentFileName = attachment?.FileName,
                AttachmentFilePath = attachment?.FilePath,
                ResponseText = c["response-text"] as string,
                ResponseDate = c["response-date"] as DateTime?,
                ReplyAttachmentId = Id(c["reply-attachment"]),
                ReplyAttachmentFileName = reply?.FileName,
                ReplyAttachmentFilePath = reply?.FilePath,
                ClosedByName = c["closed-by"] as string,
                ClosedDate = c["closed-date"] as DateTime?,
                MarksRevisionRequired = c["marks-revision-required"] is true,
                TriggeredRevisionId = triggered,
                TriggeredRevisionNo = triggered is { } t && revisions.TryGetValue(t, out var rn) ? rn : null
            };
        }).ToList();
    }

    public async Task<int> AddCommentAsync(int documentId, string commentText, string? raisedByName,
        int? vdrSubmissionId = null, string? sheet = null, string? zone = null, string? reference = null,
        string? category = null, string? severity = null, string? requiredAction = null, DateTime? dueDate = null,
        int? attachmentId = null, int? pageNumber = null, double? pinX = null, double? pinY = null,
        bool marksRevisionRequired = false)
    {
        // طبق استاندارد: شماره‌ی یکتای ترتیبی به‌ازای هر مدرک (C-001, C-002, ...) - نه یک شماره‌ی سراسری (the model's own numbering counts the whole table, so the number is given)
        var existingCount = await _rows.CountAsync(Model, new JsonObject { ["vdr-item"] = documentId });
        var created = await _creator.CreateAsync(Model, new Dictionary<string, object?>
        {
            ["vdr-item"] = documentId, ["comment-no"] = $"C-{(existingCount + 1):000}", ["submission"] = vdrSubmissionId, ["sheet"] = sheet, ["zone"] = zone, ["reference"] = reference, ["comment-category"] = category, ["comment-severity"] = severity,
            ["required-action"] = requiredAction, ["due-date"] = dueDate, ["comment-text"] = commentText, ["raised-by"] = raisedByName, ["action-status"] = "OpenComment", ["attachment"] = attachmentId,
            ["page-number"] = pageNumber, ["pin-x"] = pinX, ["pin-y"] = pinY, ["marks-revision-required"] = marksRevisionRequired,
        });
        return created.Id ?? throw new InvalidOperationException(created.Refusal ?? "The comment was not written.");
    }

    public async Task SetActionStatusAsync(int commentId, string actionStatus)
    {
        // closed-date is the model's own formula: set when the status is Closed; a comment that is gone is left alone, as before
        if (await _rows.CountAsync(Model, new JsonObject { ["id"] = commentId }) == 0) return;
        if (await _rows.UpdateAsync(Model, commentId, new Dictionary<string, object?> { ["action-status"] = actionStatus }) is { } refusal) throw new InvalidOperationException(refusal);
    }

    public async Task RecordResponseAsync(int commentId, string? responseText, int? replyAttachmentId = null)
    {
        var current = (await _rows.RowsAsync(Model, ["action-status", "reply-attachment"], new JsonObject { ["id"] = commentId })).FirstOrDefault();
        if (current is null) return;

        // the response date is the model's own formula (set once there is a response text or a reply file)
        var changes = new Dictionary<string, object?> { ["response-text"] = responseText, ["reply-attachment"] = replyAttachmentId ?? Id(current["reply-attachment"]) };
        // ثبت پاسخ Vendor یعنی آماده‌ی بررسی توسط مهندس دیسیپلین است؛ تعیین Closed/Verified
        // نهایی همچنان با اقدام دستی مهندس از طریق SetActionStatusAsync انجام می‌شود
        if (current["action-status"] as string is "OpenComment" or "VendorResponsePending") changes["action-status"] = "Verified";
        if (await _rows.UpdateAsync(Model, commentId, changes) is { } refusal) throw new InvalidOperationException(refusal);
    }
}
