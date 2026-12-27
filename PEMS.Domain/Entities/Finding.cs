using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Finding : BaseEntity
{
    public int FindingId { get; set; }

    public int EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public int? ConditionReadingId { get; set; }
    public ConditionReading? ConditionReading { get; set; }

    public int? InspectionRecordId { get; set; }
    public InspectionRecord? InspectionRecord { get; set; }

    public DateTime ObservedAt { get; set; } = DateTime.Now;

    public string Description { get; set; } = string.Empty;

    public string? RecommendedAction { get; set; }

    // Normal, Warning, Alarm, Critical - وضعیت در لحظه‌ی مشاهده (از ConditionReading.EvaluationStatus
    // یا InspectionRecord.Condition کپی می‌شود، نه دوباره محاسبه)
    public string Condition { get; set; } = string.Empty;

    // اختیاری - پیوند به طبقه‌بندی خرابی موجود (RCM-FMEA)، هرگز اختراع تازه
    public int? FailureModeId { get; set; }
    public FailureMode? FailureMode { get; set; }

    public int? FailureCauseId { get; set; }
    public FailureCause? FailureCause { get; set; }

    public int? WorkRequestId { get; set; }
    public WorkRequest? WorkRequest { get; set; }

    // Open, Linked, Closed
    public string Status { get; set; } = "Open";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
