namespace PEMS.Application.Interfaces;

public sealed record ReviewHeadRow(int Id, string DocumentNo, string Title, string Stage, string Status, string? AiStatus);
public sealed record ReviewStageRow(string Stage, bool Current);
public sealed record ReviewClassificationRow(int Id, string Confidence, string Status, string? Discipline, string? Vendor, string? Mr, string? Revision, string? Purpose, string? Type, bool CanReview, string HasVendor, string HasMr, string HasRevision, string HasPurpose);
public sealed record ReviewTagRow(int Id, string Tag, string Source, string Status, string Confidence, bool CanReview);
public sealed record ReviewCommentRow(int Id, string Comment, string? RaisedBy, DateTime Raised, string Status, string? Response, bool CanRespond);
public sealed record TransmittalCreateAnswer(bool Success, string? Error, int NewId);
public sealed record IntelligenceCountsRow(int Id, int Total, int PendingClassification, int PendingTags, int OpenComments);
public sealed record IntelligenceStageRow(int Id, string Stage, int Count);
public sealed record IntelligencePendingRow(int Id, string DocumentNo, string Title, string Stage, int PendingClassifications, int PendingTags);
