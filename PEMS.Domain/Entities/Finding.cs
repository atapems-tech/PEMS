using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>A finding, readable by itself: equipment, source, status and description. Its source is exactly one of two optional keys, a condition reading
/// or an inspection record (checked by the service; EF has no such constraint). It repeats neither the work request (WorkRequestId links it) nor the
/// failure classification (it links FailureMode and FailureCause of FailureTaxonomy.cs).</summary>
public class Finding : BaseEntity
{
    public int FindingId { get; set; }

    public int EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    // دقیقاً یکی از این دو باید پر باشد - منبع واقعیِ این یافته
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

    // فقط بعد از ایجاد/پیوند موفق یک WorkRequest واقعی پر می‌شود
    public int? WorkRequestId { get; set; }
    public WorkRequest? WorkRequest { get; set; }

    // Open, Linked, Closed
    public string Status { get; set; } = "Open";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
