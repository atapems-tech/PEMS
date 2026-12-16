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
public sealed class DocumentFileFunctions(PEMSDbContext context, IFileStorageService storage, IDocumentCommentService comments, IFtpUploadService ftp)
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

    [PEMS.Application.Common.PemsOperation("VdrFiles", "AddComment")]
    public async Task<(bool Success, string? Error)> AddVdrCommentAsync(int vdrItemId, int vdrSubmissionId, string commentText, string? raisedByName, string? sheet, string? zone, string? reference, string? category, string? severity, string? requiredAction,
        DateTime? dueDate, OperationFile? attachment, int? pageNumber, double? pinX, double? pinY)
    {
        var attachmentId = await SaveAsync(attachment, "vdr/comments");
        await comments.AddCommentAsync(vdrItemId, commentText, raisedByName, vdrSubmissionId, sheet, zone, reference, category, severity, requiredAction, dueDate, attachmentId, pageNumber, pinX, pinY);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("VdrFiles", "RecordCommentResponse")]
    public async Task<(bool Success, string? Error)> RecordVdrResponseAsync(int commentId, string? responseText, OperationFile? replyAttachment)
    {
        var attachmentId = await SaveAsync(replyAttachment, "vdr/replies");
        await comments.RecordResponseAsync(commentId, responseText, attachmentId);
        return (true, null);
    }

    /// <summary>The file of the Files tab: stored in PEMS and linked to the submission as its document, comment sheet or reply sheet (kind Main, CommentSheet, ReplySheet); a new file replaces the link of that kind.</summary>
    [PEMS.Application.Common.PemsOperation("VdrFiles", "UploadSubmissionFile", "VDR.Edit")]
    public async Task<(bool Success, string? Error)> UploadVdrSubmissionFileAsync(int vdrItemId, int submissionId, string kind, OperationFile? file)
    {
        var folder = PEMS.Web.Helpers.VdrFiles.FolderOf(kind);
        var submission = await context.VDRSubmissions.FirstOrDefaultAsync(x => x.VDRSubmissionId == submissionId && x.VDRItemId == vdrItemId);
        if (folder is null || submission is null) throw new InvalidOperationException("The submission was not found.");
        if (file is null || file.Bytes.Length == 0) return (false, "فایلی انتخاب نشده.");
        var attachmentId = await SaveAsync(file, "vdr/" + folder);
        if (attachmentId is not int id) return (true, null);
        switch (kind)
        {
            case "Main": submission.AttachmentId = id; break;
            case "CommentSheet": submission.CommentSheetAttachmentId = id; break;
            default: submission.ReplySheetAttachmentId = id; break;
        }
        await context.SaveChangesAsync();
        return (true, $"File uploaded: {file.FileName}");
    }

    /// <summary>SCRUM-889 (baseline VDRController.UploadToFtp): sends the vendor file of a submission to the configured FTP server; the item's FTP folder (or project/vendor/document) is kept, and the submission records the date and remote path. PEMS keeps no copy.</summary>
    [PEMS.Application.Common.PemsOperation("VdrFiles", "UploadToFtp", "VDR.Edit")]
    public async Task<(bool Success, string? Error)> UploadVdrToFtpAsync(int vdrItemId, int submissionId, OperationFile? file)
    {
        var item = await context.VDRItems.Include(x => x.Project).Include(x => x.Vendor).FirstOrDefaultAsync(x => x.DocumentId == vdrItemId);
        var submission = await context.VDRSubmissions.FirstOrDefaultAsync(x => x.VDRSubmissionId == submissionId && x.VDRItemId == vdrItemId);
        if (item is null || submission is null) throw new InvalidOperationException("The submission was not found.");
        if (file is null || file.Bytes.Length == 0) return (false, "فایلی انتخاب نشده.");
        var remoteFolder = !string.IsNullOrWhiteSpace(item.FolderNoOnFtp) ? item.FolderNoOnFtp! : $"{item.Project?.ProjectCode}/{item.Vendor?.Name}/{item.DocumentNumber}";
        string remotePath;
        try
        {
            await using var stream = new MemoryStream(file.Bytes);
            remotePath = await ftp.UploadAsync(stream, file.FileName, remoteFolder);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, "آپلود روی FTP ناموفق بود.");
        }
        submission.FtpUploadedDate = DateTime.Now;
        submission.FtpRemotePath = remotePath;
        if (string.IsNullOrWhiteSpace(item.FolderNoOnFtp)) item.FolderNoOnFtp = remoteFolder;
        await context.SaveChangesAsync();
        return (true, $"روی FTP آپلود شد: {remotePath}");
    }

    [PEMS.Application.Common.PemsOperation("VdrFiles", "UploadCommentSheet")]
    public async Task<(bool Success, string? Error)> UploadVdrCommentSheetAsync(int submissionId, OperationFile file)
    {
        var attachmentId = await SaveAsync(file, "vdr/comment-sheets");
        var submission = await context.VDRSubmissions.FirstOrDefaultAsync(x => x.VDRSubmissionId == submissionId);
        if (submission is null || !attachmentId.HasValue) return (true, null);
        submission.CommentSheetAttachmentId = attachmentId.Value;
        await context.SaveChangesAsync();
        return (true, "Comment sheet attached");
    }

    [PEMS.Application.Common.PemsOperation("VdrFiles", "UploadReplySheet")]
    public async Task<(bool Success, string? Error)> UploadVdrReplySheetAsync(int submissionId, OperationFile file)
    {
        var attachmentId = await SaveAsync(file, "vdr/reply-sheets");
        var submission = await context.VDRSubmissions.FirstOrDefaultAsync(x => x.VDRSubmissionId == submissionId);
        if (submission is null || !attachmentId.HasValue) return (true, null);
        submission.ReplySheetAttachmentId = attachmentId.Value;
        await context.SaveChangesAsync();
        return (true, "Reply sheet attached");
    }
}
