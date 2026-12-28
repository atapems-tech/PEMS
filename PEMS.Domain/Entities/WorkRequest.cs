using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class WorkRequest : BaseEntity
{
    public int WorkRequestId { get; set; }

    public string RequestNumber { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int RequestedById { get; set; }
    public Employee? RequestedBy { get; set; }

    public DateTime RequestedDate { get; set; } = DateTime.Now;

    public int? EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public int? AssetId { get; set; }
    public Asset? Asset { get; set; }

    public int? FunctionalLocationId { get; set; }
    public FunctionalLocation? FunctionalLocation { get; set; }

    public string? ReportedCondition { get; set; }

    // Low, Medium, High, Critical
    public string Priority { get; set; } = "Medium";

    public int? SuggestedDisciplineId { get; set; }
    public Discipline? SuggestedDiscipline { get; set; }

    // Draft, Submitted, UnderReview, Approved, Rejected, Planned, Converted, Cancelled
    public string Status { get; set; } = "Draft";

    public int? ReviewedById { get; set; }
    public Employee? ReviewedBy { get; set; }

    public DateTime? ReviewedDate { get; set; }

    public string? RejectionReason { get; set; }

    public int? ApprovedById { get; set; }
    public Employee? ApprovedBy { get; set; }

    public DateTime? ApprovedDate { get; set; }

    public int? LinkedWorkOrderId { get; set; }
    public WorkOrder? LinkedWorkOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public string SourceType { get; set; } = "Manual";

    public string? SourceIdentifier { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    // A4: ارزیابی ریسک/HSE (ماتریس ۵×۵ طبق رویه‌ی استاندارد ISO 31000 / API RP 580): احتمال × شدت → امتیاز → سطح ریسک → اولویت مشتق‌شده + SLA. اولویت نهایی
    // هرگز پایین‌تر از اولویت اعلامی کاربر یا ریسک مشتق‌شده نیست؛ HSE-related حداقل High و Emergency همیشه Critical است.
    public bool IsHseRelated { get; set; }

    public bool IsEmergency { get; set; }

    public int? RiskLikelihood { get; set; }

    public int? RiskSeverity { get; set; }

    public int? RiskScore { get; set; }

    /// <summary>Low, Medium, High, Critical (از امتیاز ماتریس)</summary>
    [System.ComponentModel.DataAnnotations.MaxLength(20)]
    public string? RiskLevel { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(20)]
    public string? RequestedPriority { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string? PriorityRationale { get; set; }

    public DateTime? ResponseDueDate { get; set; }
    public DateTime? ResolutionDueDate { get; set; }

    public int? FailureModeId { get; set; }
    public FailureMode? FailureMode { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string? FailureEffect { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.Column(TypeName = "decimal(9,2)")]
    public decimal? ReportedDowntimeHours { get; set; }
}
