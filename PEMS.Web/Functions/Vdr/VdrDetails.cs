using PEMS.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Vdr;

/// <summary>
/// SCRUM-1335 (W4-D): in the named-function home of the module vdr: the operations of the area VdrDetails, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-830: the VDR item page as read operations over the services of VDRController.Details.
/// Contract: SCRUM-830: the reads of the VDR item page (VDRController.Details) and the pin of the document viewer as operations over the same services; rights as the controller.
/// </summary>
public sealed class VdrDetailsFunctions(IDocumentCommentService comments, ILetterService letters, PEMSDbContext context, IStringLocalizer<SharedResource> localizer)
{
    private string Loc(string prefix, string? v) => VdrUi.Loc(localizer, prefix, v);

    [PEMS.Application.Common.PemsOperation("VdrDetail", "Comments", "VDR.View")]
    public async Task<List<VdrCommentRow>> CommentsAsync(int id)
        => (await comments.GetForDocumentAsync(id)).Select(c => new VdrCommentRow(c.VDRCommentId, c.CommentNo, c.RevisionNo,
            string.IsNullOrEmpty(c.Category) ? null : Loc("Vd_Cat_", c.Category), string.IsNullOrEmpty(c.Severity) ? null : Loc("Vd_Sev_", c.Severity), $"{c.Sheet} {c.Zone}".Trim(), c.CommentText, c.RequiredAction, c.RaisedByName, c.RaisedDate, Loc("St_", c.ActionStatus), c.ResponseText,
            string.IsNullOrEmpty(c.ResponseText) && string.IsNullOrEmpty(c.ReplyAttachmentFilePath), c.AttachmentId.HasValue ? $"/Files/Download/{c.AttachmentId}" : null, c.ReplyAttachmentId.HasValue ? $"/Files/Download/{c.ReplyAttachmentId}" : null)).ToList();

    [PEMS.Application.Common.PemsOperation("VdrDetail", "Letters", "VDR.View")]
    public async Task<List<VdrLetterRow>> LettersAsync(int id)
        => (await letters.GetRelatedToDocumentAsync(id)).Select(l => new VdrLetterRow(l.LetterId, l.LetterType, l.LetterNumber, l.Subject, l.LetterDate, l.Status)).ToList();

    [PEMS.Application.Common.PemsOperation("VdrDetail", "Pins", "VDR.View")]
    public async Task<List<VdrPinRow>> PinsAsync(int id)
    {
        var submission = await context.VDRSubmissions.AsNoTracking().Where(x => x.VDRItemId == id && x.AttachmentId != null).OrderByDescending(x => x.RevisionNo).Select(x => (int?)x.VDRSubmissionId).FirstOrDefaultAsync();
        if (submission == null) return [];
        return (await comments.GetForDocumentAsync(id)).Where(c => c.VDRSubmissionId == submission && c.PageNumber.HasValue)
            .Select(c => new VdrPinRow(c.VDRCommentId, c.PageNumber!.Value, c.PinX ?? 0, c.PinY ?? 0, c.CommentNo + ": " + c.CommentText)).ToList();
    }

    /// <summary>A pin put on a page of the viewer is a comment of the submission whose main file is shown (the same comment the Add comment form makes, with the note as its text).</summary>
    [PEMS.Application.Common.PemsOperation("VdrDetail", "AddPin", "VDR.Edit")]
    public async Task<VdrPinAnswer> AddPinAsync(int fileId, int page, double x, double y, string note, string? userName)
    {
        var submission = await context.VDRSubmissions.AsNoTracking().Where(s => s.AttachmentId == fileId).Select(s => new { s.VDRSubmissionId, s.VDRItemId }).FirstOrDefaultAsync()
            ?? throw new InvalidOperationException("The file is not the main file of a submission.");
        var commentId = await comments.AddCommentAsync(submission.VDRItemId, note, userName, submission.VDRSubmissionId, pageNumber: page, pinX: x, pinY: y);
        return new VdrPinAnswer(commentId);
    }
}
