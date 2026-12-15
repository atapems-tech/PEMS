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
public sealed record VdrListRow(int Id, string DocumentNumber, string? Description, string? Type, string Vendor, string Project, string? Discipline, int? Revision, string? LatestCategory, string Status, bool Overdue);
public sealed record VdrDashboardRow(int Id, int Total, int Overdue, int SlaOverdue, int OnTimePercent, int VendorsAtRisk);
/// <summary>SCRUM-889 (baseline VDR index "Vendor delay risk" chip): one vendor with overdue items, for the list under the risk tile.</summary>
public sealed record VdrRiskVendorRow(int Id, string VendorName, int? VendorId, int Overdue, double AverageDelayDays, string RiskLevel);
public sealed record MdbListRow(int Id, string Equipment, string Vendor, string? Po, string Project, DateTime? PlannedIssue, DateTime? IndexDue, bool IndexOverdue, string Status, string HardCopy, string SoftCopy);
public sealed record MdbHeadRow(int Id, string Equipment, string Vendor, string Project, string? Po, string Status, DateTime? PlannedIssue, DateTime? IndexDue, bool IndexOverdue, DateTime? IndexSubmitted, string HardCopy, string SoftCopy,
    bool CanIndex, bool CanFinal, bool CanHardCopy, bool CanSoftCopy);
public sealed record MdbDocRow(int Id, string Part, string? DocumentNo, string Title, int? DvdVolume, string NotApplicable, string? Notes);
public sealed record TransmittalListRow(int Id, string No, string Project, string From, string To, string Purpose, int Items, string Status, bool ResponseOverdue, DateTime Date);
public sealed record TransmittalHeadRow(int Id, string No, string Status, string Project, string From, string To, string Purpose, DateTime Created, DateTime? Sent, string? Description, string? ReissuedFrom, string? SupersededBy, string? Cancelled,
    bool ResponseRequired, DateTime? ResponseDue, bool ResponseOverdue, DateTime? ResponseReceived, string? ResponseNote, bool CanSend, bool CanCancel, bool CanRecordResponse, bool CanReissue, bool Locked, int? SupersedesId, int? SupersededById);
public sealed record TransmittalRecipientRow(int Id, string Name, string Type, string? Organization, string ResponseRequired, string Acknowledgement, bool CanAcknowledge);
public sealed record TransmittalItemRow(int Id, string DocumentNo, string Title, string Revision, string File, string? Remarks);
public sealed record TransmittalCreateAnswer(bool Success, string? Error, int NewId);
public sealed record DccCountsRow(int Id, int PendingIssue, int UnlinkedIncoming);
public sealed record DccLetterRow(int Id, string Number, string? Sender, string? Subject, DateTime Date, string Link);
public sealed record IntelligenceCountsRow(int Id, int Total, int PendingClassification, int PendingTags, int OpenComments);
public sealed record IntelligenceStageRow(int Id, string Stage, int Count);
public sealed record IntelligencePendingRow(int Id, string DocumentNo, string Title, string Stage, int PendingClassifications, int PendingTags);
