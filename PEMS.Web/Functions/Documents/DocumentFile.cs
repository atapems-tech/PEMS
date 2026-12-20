using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Documents;

/// <summary>
/// SCRUM-1330 (W3-D): in the named-function home of the module documents: the operations of the area DocumentFile, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-690, 761, 685: the file-carrying commands of the engineering document and VDR pages (the storage folders and rows are the ones the controllers used).
/// Contract: SCRUM-690, 761, 685: the commands of the engineering document and VDR pages that carry a file (a comment or reply with an attachment, a comment or reply sheet). Same storage, same rows, same texts as the controllers had; the upload profile of the action checks the file.
/// </summary>
public sealed class DocumentFileFunctions(PEMSDbContext context, IFileStorageService storage, IDocumentCommentService comments)
{
    private async Task<int?> SaveAsync(OperationFile? file, string folder)
    {
        if (file is null || file.Bytes.Length == 0) return null;
        string storageKey;
        await using (var stream = new MemoryStream(file.Bytes)) storageKey = await storage.SaveAsync(folder, file.FileName, stream);
        var attachment = new DocumentAttachment
        {
            FileName = file.FileName,
            FileExtension = Path.GetExtension(file.FileName),
            FilePath = storageKey,
            FileSize = file.Bytes.Length,
            MimeType = file.ContentType,
            UploadDate = DateTime.Now,
            IsActive = true,
            AIStatus = "NotApplicable"
        };
        await context.DocumentAttachments.AddAsync(attachment);
        await context.SaveChangesAsync();
        return attachment.AttachmentId;
    }

    [PEMS.Application.Common.PemsOperation("EngineeringDocumentFiles", "AddComment")]
    public async Task<(bool Success, string? Error)> AddEngineeringCommentAsync(int documentId, string commentText, string? raisedByName, string? sheet, string? zone, string? reference, string? category, string? severity, string? requiredAction,
        DateTime? dueDate, OperationFile? attachment, int? pageNumber, double? pinX, double? pinY, bool marksRevisionRequired)
    {
        var attachmentId = await SaveAsync(attachment, "engineering-comments/comments");
        await comments.AddCommentAsync(documentId, commentText, raisedByName, null, sheet, zone, reference, category, severity, requiredAction, dueDate, attachmentId, pageNumber, pinX, pinY, marksRevisionRequired);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("EngineeringDocumentFiles", "RecordCommentResponse")]
    public async Task<(bool Success, string? Error)> RecordEngineeringResponseAsync(int commentId, string? responseText, OperationFile? replyAttachment)
    {
        var attachmentId = await SaveAsync(replyAttachment, "engineering-comments/replies");
        await comments.RecordResponseAsync(commentId, responseText, attachmentId);
        return (true, null);
    }
}
