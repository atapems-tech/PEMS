namespace PEMS.Application.Interfaces;

/// <summary>One analysed file of the AI extraction list.</summary>
public sealed record AiExtractionFileRow(int AttachmentId, string FileName, string DocumentNo, string Summary, string Confidence, int PendingTags, int PendingSpecs);

/// <summary>The header of the review page (one row).</summary>
public sealed record AiExtractionReviewRow(string FileName, string Confidence, string Summary, int DocumentId);

public sealed record AiExtractedTagRow(int ExtractedTagId, int AttachmentId, string TagNumber, string TagType, string Area, string Service, string Description, string Status);

public sealed record AiExtractedSpecRow(int ExtractedSpecificationId, int AttachmentId, string RelatedTag, string Field, string Value, string Unit, string Status);
