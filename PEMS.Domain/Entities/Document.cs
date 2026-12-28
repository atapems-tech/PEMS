using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Document : BaseEntity
{
    public int DocumentId { get; set; }

    // Engineering, Vendor, Contract, Maintenance, Construction
    public string DocumentKind { get; set; } = "Engineering";

    public string DocumentNo { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    // Drawing, Datasheet, Procedure, Report, P&ID, DWG, DSH, PRC, RPT, ...
    public string DocumentType { get; set; } = string.Empty;

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public int? DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public string? Area { get; set; }

    public string? RevisionNo { get; set; }

    // Review Status: Draft, Submitted, Under Review, Approved, Approved With Comments, Rejected, Revise & Resubmit, Issued, Superseded, Archived ...
    public string Status { get; set; } = "Draft";

    public string? CommentStatus { get; set; }

    public bool IsFrozen { get; set; }
    public DateTime? FrozenDate { get; set; }
    public int? FrozenById { get; set; }
    public Employee? FrozenByEmployee { get; set; }
    public string? FreezeReason { get; set; }

    public DateTime? UnfrozenDate { get; set; }
    public int? UnfrozenById { get; set; }
    public Employee? UnfrozenByEmployee { get; set; }
    public string? UnfreezeReason { get; set; }

    public bool IsOnHold { get; set; }

    public DateTime? PlannedDate { get; set; }
    public DateTime? ActualDate { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int? DelayDays
    {
        get
        {
            if (PlannedDate == null) return null;

            var reference = ActualDate ?? (PlannedDate < DateTime.Now ? DateTime.Now : (DateTime?)null);

            if (reference == null) return null;

            return (int)(reference.Value - PlannedDate.Value).TotalDays;
        }
    }

    // AI Document Intelligence workflow stage (مشترک بین همه‌ی انواع مدرک): Uploaded, AIProcessing, Classified, DisciplineAssigned, UnderReview, CommentOpen,
    // Revision, Approved, KnowledgeBase
    public string AIWorkflowStage { get; set; } = "Uploaded";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public DateTime? ModifiedDate { get; set; }


}
