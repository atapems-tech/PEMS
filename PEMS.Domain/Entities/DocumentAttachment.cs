using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class DocumentAttachment : IStoredFile
{
    [Key]
    public int AttachmentId { get; set; }


    public int? DocumentId { get; set; }

    public int? DocumentRevisionId { get; set; }
    public DocumentRevision? DocumentRevision { get; set; }

    public bool IsOfficial { get; set; }

    public string? FileRole { get; set; }

    public string? FileHash { get; set; }

    public int? UploadedById { get; set; }
    public Employee? UploadedBy { get; set; }

    public EngineeringDocument? Document { get; set; }


    public int? IntakeProjectId { get; set; }
    public Project? IntakeProject { get; set; }

    // Uploaded, Classifying, PendingEngineeringReview, PendingManualClassification, Routed, Rejected
    public string? IntakeStage { get; set; }

    // MDR, VDR, MR, MRQ, Contract, CMMS, Unrouted
    public string? RoutedModule { get; set; }

    public int? RoutedEntityId { get; set; }

    public int? LetterId { get; set; }
    public Letter? Letter { get; set; }

    public int? TechnicalQueryId { get; set; }
    public TechnicalQuery? TechnicalQuery { get; set; }

    public int? MOCId { get; set; }
    public MOC? MOC { get; set; }


    public string FileName { get; set; } = string.Empty;

    public string FileExtension { get; set; } = string.Empty;

    public string FilePath { get; set; } = string.Empty;

    public long FileSize { get; set; }

    public string? MimeType { get; set; }

    public string AIStatus { get; set; } = "Pending";

    public string? AISummary { get; set; }

    public string? AIKeywords { get; set; }

    public string? AITags { get; set; }

    public double? AIConfidence { get; set; }

    public string? AIError { get; set; }

    public DateTime? AIProcessedDate { get; set; }

    public DateTime UploadDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;

    public ICollection<AIExtractedTag> ExtractedTags { get; set; } = new List<AIExtractedTag>();

}