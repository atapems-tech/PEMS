namespace PEMS.Application.Interfaces;

/// <summary>One file of the AI intake queue.</summary>
public sealed record IntakeQueueRow(int AttachmentId, string FileName, string Project, string AiStatus, string Stage, string RoutedModule, DateTime UploadDate, string Confidence, string PredictedCategory, string SuggestedModule);

/// <summary>One file with what the AI suggests (one row), for the reviewer to confirm or correct.</summary>
public sealed record IntakeDetailRow(int AttachmentId, string FileName, string Project, string AiStatus, string AiError, string Stage, string RoutedModule, string Category, string DocumentType, string Discipline, string ProjectHint,
    string Area, string Unit, string System, string Subsystem, string Revision, string IssuePurpose, string Vendor, string MrNumber, string EquipmentTag, string Confidence, string ConfidenceLevel, string SuggestedModule, string ReviewStatus);
