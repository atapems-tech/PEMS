namespace PEMS.Application.Interfaces;

public sealed record LetterHeadRow(int Id, string Number, string Subject, string Type, string Status, string Priority, string Confidentiality, string? Project, string? Discipline, string? Sender, string? Receiver, DateTime Date, string? Reference, string? Category,
    bool ResponseRequired, DateTime? ResponseDue, bool ResponseAnswered, bool ResponseOverdue, string? SignedBy, DateTime? SignedDate, string Body, string? Tags,
    bool CanEdit, bool CanSend, bool CanArchive, bool CanSubmit, bool CanApprove, bool CanIssue, bool CanClose, bool CanReplyRefer, bool CanSign, bool CanResponse, bool CanAudit,
    int? RelatedDocumentId = null, string? RelatedDocument = null, int? RelatedMrId = null, string? RelatedMr = null, string? ReturnReason = null, string? RejectReason = null);
public sealed record LetterRecipientRow(int Id, string Type, string Name, string Read, int LetterId = 0, bool IsRead = false);
public sealed record LetterReferralRow(int Id, string To, string? Instructions, DateTime? Due, string Status, string? ReferredBy, DateTime Referred, string? ResponseNote, bool Overdue, bool CanComplete, int LetterId = 0, bool IsRead = false);
/// <summary>SCRUM-845: one earlier or later message of the conversation of a letter (the original, its replies and referrals); the body as plain text.</summary>
public sealed record LetterConversationRow(int Id, string Sender, string Kind, string Tone, DateTime Date, string Text);
/// <remarks>SCRUM-845: <paramref name="CanRemove"/> is true for the author of a letter still being written (draft or returned), who could remove a file in the baseline composer.</remarks>
public sealed record LetterAttachmentRow(int Id, string File, int LetterId = 0, bool CanRemove = false);
public sealed record LetterStepRow(int Id, int Order, string Approver, string Status, DateTime? Decided, string? Comment, bool Current, bool CanReassign, string StepState = "upcoming");
public sealed record LetterReviewRow(int Id, string? Reviewer, string Decision, string? Comment, DateTime Created);
public sealed record LetterTimelineRow(int Id, DateTime When, string Type, string Description, string? By);
public sealed record LetterTagRow(int Id, string Name);
public sealed record LetterOption(string Value, string Label);
