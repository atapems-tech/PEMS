namespace PEMS.Application.Interfaces;

public sealed record VdrCommentRow(int Id, string No, int Revision, string? Category, string? Severity, string? Location, string Comment, string? RequiredAction, string? RaisedBy, DateTime Raised, string Status, string? Response, bool CanReply, string? AttachmentUrl, string? ReplyAttachmentUrl);
public sealed record VdrLetterRow(int Id, string Type, string Number, string Subject, DateTime Date, string Status);
public sealed record VdrPinRow(int Id, int Page, double X, double Y, string Note);
public sealed record VdrPinAnswer(int Id);

/// <summary>One discipline line of a review (used by the work-order review as well).</summary>
public class VdrReviewStatusItemDto
{
    public int DisciplineId { get; set; }
    public string DisciplineName { get; set; } = "";
    public string Status { get; set; } = "";
}
