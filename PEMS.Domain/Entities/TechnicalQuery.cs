using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class TechnicalQuery : BaseEntity
{
    public int TechnicalQueryId { get; set; }

    public string QueryNumber { get; set; } = string.Empty;

    public string QueryType { get; set; } = "TQ";

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public int DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public string Subject { get; set; } = string.Empty;
    public string? Description { get; set; }

    // اتصال اختیاری به مدرک مرتبط (چه مهندسی چه VDR - چون DocumentId کلید مشترک است)
    public int? RelatedDocumentId { get; set; }
    public Document? RelatedDocument { get; set; }

    public int? RelatedEquipmentId { get; set; }
    public Equipment? RelatedEquipment { get; set; }

    public int? RaisedById { get; set; }
    public DateTime RaisedDate { get; set; } = DateTime.Now;

    public DateTime? RequiredResponseDate { get; set; }

    public string? ResponseText { get; set; }
    public int? RespondedById { get; set; }
    public DateTime? RespondedDate { get; set; }

    // Open, PendingConfirmation, Answered, Closed, Reopened
    public string Status { get; set; } = "Open";

    // Low, Normal, High, Urgent
    public string Priority { get; set; } = "Normal";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<DocumentAttachment> Attachments { get; set; } = new List<DocumentAttachment>();

    public bool IsOverdue =>
        Status is "Open" or "Reopened" &&
        RequiredResponseDate.HasValue &&
        RequiredResponseDate.Value < DateTime.Now;
}
