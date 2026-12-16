namespace PEMS.Application.Interfaces;

public sealed record EngDocHeadRow(int Id, string DocumentNo, string Title, string Status, string Revision, bool Frozen, bool OnHold, string? Project, string? Discipline, string? Area, string? Type, DateTime Created, string? Description, string? IssuePurpose, string? PreparedBy, string? CheckedBy, string? ApprovedBy,
    string? CommentStatus, string? ClientResponse, string? Equipment, int? EquipmentId, string? Contract, int? ContractId, string? NextStep, string? FrozenNote, string? PidOf, string Stage, string StageLabel,
    bool CanSubmit, bool CanCheck, bool CanReject, bool CanRevise, bool CanIdc, string? Waiting, bool CanApprove, bool CanIssue, bool CanClient, bool CanNewRevision, bool CanFreeze, bool CanUnfreeze, bool CanHold, bool CanRelease, bool CanAssign, string SubmitLabel,
    string? CheckedSignature = null, string? ApprovedSignature = null);
public sealed record EngDocStageRow(string Stage, string Step, string StepLabel, string StepName = "", string StepRole = "");
public sealed record EngDocFileRow(int Id, string FileName, string? Revision, string? Role, string Official, string Size, string? AiStatus, DateTime Uploaded, bool AiDone, string Verified);
public sealed record EngDocIdcRow(int Id, string Discipline, string Status, string? Comment, string? RespondedBy, DateTime? Responded);
public sealed record EngDocRevisionRow(int Id, string Revision, string Status, string? Reason, string? CreatedBy, string? Reviewer, string? ApprovedBy, DateTime Created, DateTime? Issued, DateTime? Effective, string? Supersedes, string? Change, string? VendorComment, string? ClientReview);
public sealed record EngDocHistoryRow(int Id, DateTime When, string Action, string? From, string? To, string? Decision, string? By, string? Comment);
public sealed record EngDocHoldRow(int Id, string Reason, DateTime Held, string? By, string? Discipline, DateTime? Released, string? ReleasedBy, string? ReleaseReason);
public sealed record EngDocTransmittalRow(int Id, string No, string Status, DateTime Date, DateTime? Sent, string Purpose, string Revision);
public sealed record EngDocLetterRow(int Id, string Type, string Number, string Subject, DateTime Date, string Status);
public sealed record EngDocCommentRow(int Id, string No, string? Category, string? Severity, string? Location, string Comment, string? RequiredAction, string? RaisedBy, DateTime Raised, string Status, string? Response, bool CanReply, bool MarksRevision, string? AttachmentUrl, string? ReplyAttachmentUrl);
public sealed record EngDocPreviewRow(int Id, string Src, string Title);
public sealed record EngDocPinRow(int Id, int Page, double X, double Y, string Note);
public sealed record EngDocPinAnswer(int Id);
public sealed record EngDocOption(string Value, string Label);
