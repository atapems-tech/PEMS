namespace PEMS.Application.Interfaces;

public sealed record VdrHeadRow(int Id, string DocumentNumber, string Status, bool Overdue, int Revision, string Vendor, int VendorId, string Project, string? Type, string? Po, string? Equipment, int? EquipmentId, string? Discipline, int? Class, DateTime? PlannedFirstIssue,
    string? VendorFormatNo, string? Description, bool OnHold, string? HoldReason, string? Stage, bool CanEdit, bool CanHold, bool CanRelease, bool CanDeactivate, bool CanStart, bool CanRespond, string? Waiting, bool CanLead, bool CanReturn, int NextRevision,
    bool CanAddComment, string PlannedIso, string EditDescription, string EditClass, string EditEquipment, string EditDiscipline, bool CanNumbers = false, string? VendorHref = null);
public sealed record VdrStageRow(string Stage, string Step, string StepLabel, string StepName = "", string StepRole = "");
public sealed record VdrDisciplineReviewRow(int Id, string Discipline, string Status);
public sealed record VdrSubmissionRow(int Id, int Revision, string? VendorTransmittal, string? ClientTransmittal, DateTime? VendorIssued, string? Purpose, string? Due, string? Ftp, string? CommentSheetNo, DateTime? CommentDate, string? Category, bool Resubmission, bool CanCommentSheet, bool CanReplySheet,
    int? CommentSheetFile, int? ReplySheetFile, int? ClientTransmittalId = null);
public sealed record VdrFileRow(int Id, string FileName, int Revision, string Kind, string PreviewUrl, string DownloadUrl, bool CanPreview);
public sealed record VdrCommentRow(int Id, string No, int Revision, string? Category, string? Severity, string? Location, string Comment, string? RequiredAction, string? RaisedBy, DateTime Raised, string Status, string? Response, bool CanReply, string? AttachmentUrl, string? ReplyAttachmentUrl);
public sealed record VdrHistoryRow(int Id, DateTime When, string Action, string? From, string? To, string? Decision, string? Comment);
public sealed record VdrLetterRow(int Id, string Type, string Number, string Subject, DateTime Date, string Status);
public sealed record VdrPreviewRow(int Id, string Src, string Title);
public sealed record VdrPinRow(int Id, int Page, double X, double Y, string Note);
public sealed record VdrPinAnswer(int Id);
public sealed record VdrChoice(string Value, string Label);
