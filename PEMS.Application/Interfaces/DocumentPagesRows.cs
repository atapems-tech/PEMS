namespace PEMS.Application.Interfaces;

public sealed record DocFileResult(bool Success, string? Error, byte[] Bytes, string FileName, string ContentType);
public sealed record DocChoice(string Value, string Label);
public sealed record DocRegisterRow(int Id, string DocumentNo, string Title, string? DocumentType, string? Area, string Discipline, string Project, string Revision, string Status, bool Frozen, string? CommentStatus, int? DelayDays, DateTime? Created);
public sealed record EngDocRow(int Id, string DocumentNo, string Title, string? Project, string? Area, string? CommentStatus, string? Type, string Discipline, string Revision, string Status, bool Frozen, int? DelayDays, DateTime Created);
public sealed record EngDocCountsRow(int Id, int Total, int Approved, int Pending, int Rejected, int Frozen, int Overdue);
public sealed record ReviewHeadRow(int Id, string DocumentNo, string Title, string Stage, string Status, string? AiStatus);
public sealed record ReviewStageRow(string Stage, bool Current);
public sealed record ReviewClassificationRow(int Id, string Confidence, string Status, string? Discipline, string? Vendor, string? Mr, string? Revision, string? Purpose, string? Type, bool CanReview, string HasVendor, string HasMr, string HasRevision, string HasPurpose);
public sealed record ReviewTagRow(int Id, string Tag, string Source, string Status, string Confidence, bool CanReview);
public sealed record ReviewCommentRow(int Id, string Comment, string? RaisedBy, DateTime Raised, string Status, string? Response, bool CanRespond);
public sealed record TransmittalCreateAnswer(bool Success, string? Error, int NewId);
public sealed record DccCountsRow(int Id, int PendingIssue, int UnlinkedIncoming);
public sealed record DccLetterRow(int Id, string Number, string? Sender, string? Subject, DateTime Date, string Link);
public sealed record IntelligenceCountsRow(int Id, int Total, int PendingClassification, int PendingTags, int OpenComments);
public sealed record IntelligenceStageRow(int Id, string Stage, int Count);
public sealed record IntelligencePendingRow(int Id, string DocumentNo, string Title, string Stage, int PendingClassifications, int PendingTags);
