namespace PEMS.Application.Interfaces;

public sealed record LetterHeadRow(int Id, string Number, string Subject, string Type, string Status, string Priority, string Confidentiality, string? Project, string? Discipline, string? Sender, string? Receiver, DateTime Date, string? Reference, string? Category,
    bool ResponseRequired, DateTime? ResponseDue, bool ResponseAnswered, bool ResponseOverdue, string? SignedBy, DateTime? SignedDate, string Body, string? Tags,
    bool CanEdit, bool CanSend, bool CanArchive, bool CanSubmit, bool CanApprove, bool CanIssue, bool CanClose, bool CanReplyRefer, bool CanSign, bool CanResponse, bool CanAudit,
    int? RelatedDocumentId = null, string? RelatedDocument = null, int? RelatedMrId = null, string? RelatedMr = null, string? ReturnReason = null, string? RejectReason = null);
/// <summary>SCRUM-845: one earlier or later message of the conversation of a letter (the original, its replies and referrals); the body as plain text.</summary>
public sealed record LetterConversationRow(int Id, string Sender, string Kind, string Tone, DateTime Date, string Text);
public sealed record LetterTimelineRow(int Id, DateTime When, string Type, string Description, string? By);
public sealed record LetterOption(string Value, string Label);
