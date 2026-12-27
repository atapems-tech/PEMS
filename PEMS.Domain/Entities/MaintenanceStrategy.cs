using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaintenanceStrategy : BaseEntity
{
    public int MaintenanceStrategyId { get; set; }

    public int? EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public int? EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClass { get; set; }

    public string? Title { get; set; }

    // نوع استراتژی Preventive, Predictive, Corrective, CBM, RunToFailure
    public string StrategyType { get; set; } = string.Empty;

    public int? MaintenanceStrategyTypeId { get; set; }
    public MaintenanceStrategyType? MaintenanceStrategyTypeRef { get; set; }

    public string? FailureModeCode { get; set; }

    public int? FailureModeId { get; set; }
    public FailureMode? FailureMode { get; set; }

    public int? FailureCauseId { get; set; }
    public FailureCause? FailureCause { get; set; }

    public string? FunctionalFailure { get; set; }
    public string? FailureEffect { get; set; }
    public bool IsHiddenFailure { get; set; }

    public int? ConditionMonitoringPointId { get; set; }
    public ConditionMonitoringPoint? ConditionMonitoringPoint { get; set; }

    public string ConsequenceCategory { get; set; } = "Operational";

    public string? Justification { get; set; }

    public string RecommendedTriggerType { get; set; } = "Calendar";

    public string? Frequency { get; set; }

    public string? Description { get; set; }

    public string? TaskType { get; set; }

    public int? OwnerDisciplineId { get; set; }
    public Discipline? OwnerDiscipline { get; set; }

    public string? RequiredSkills { get; set; }

    public decimal? EstimatedDurationHours { get; set; }

    public int? DefaultIntervalDays { get; set; }

    public string? CbmParameter { get; set; }
    public string? ThresholdUnit { get; set; }
    public decimal? AlarmThreshold { get; set; }
    public decimal? TripThreshold { get; set; }
    public int? PfIntervalDays { get; set; }
    public int? InspectionIntervalDays { get; set; }

    public string? Source { get; set; }
    public DateTime? ReviewDate { get; set; }

    // چرخه‌عمر و نسخه‌بندی: Draft → InReview → Approved → Active → Superseded/Retired. نسخه‌ی تاییدشده هرگز ویرایش درجا نمی‌شود؛ تغییر = نسخه‌ی جدید.
    public string Status { get; set; } = "Draft";

    public int VersionNumber { get; set; } = 1;

    public Guid FamilyId { get; set; } = Guid.NewGuid();

    public int? SupersedesStrategyId { get; set; }

    public int? AuthorEmployeeId { get; set; }
    public int? SubmittedByEmployeeId { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public int? ApprovedByEmployeeId { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? RetiredAt { get; set; }

    public ICollection<MaintenanceStrategyAssignment> Assignments { get; set; } = new List<MaintenanceStrategyAssignment>();

    public DateTime? StartDate { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}