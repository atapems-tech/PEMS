using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The engineering assessment behind a criticality: its workflow, evidence, method version and approval by someone other than its author.
/// EquipmentCriticality stays the valid current value (the work order release gate and the readiness report read it) and is updated only at the approval here.
/// The workflow is that of FMEAAnalysis: DRAFT, UNDER_REVIEW, APPROVED, SUPERSEDED, with SupersededByAssessmentId pointing to the next one.</summary>
public class CriticalityAssessment : BaseEntity
{
    public int CriticalityAssessmentId { get; set; }

    public int EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    // طبق بند ۷/۸: روش‌شناسی این‌جا «پروژه‌ای» است (نه ادعای انطباق با ISO/API) - نسخه‌بندی
    // صریح به‌جای یک جدول پیکربندی‌پذیر جداگانه (دقیقاً همان تصمیم فاز ۴ برای S/O/D FMEA:
    // ثابت و مستند، نه یک موتور پیکربندی جدید).
    public string FrameworkVersion { get; set; } = "PEMS-CRIT-1.0";

    // DRAFT, UNDER_REVIEW, APPROVED, SUPERSEDED
    public string Status { get; set; } = "DRAFT";

    public DateTime? AssessmentDate { get; set; }
    public string? PreparedBy { get; set; }
    public string? ReviewedBy { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public int? SupersededByAssessmentId { get; set; }
    public CriticalityAssessment? SupersededByAssessment { get; set; }

    // ==============================================================================
    // طبق بند ۹: این سه بُعد عیناً همان سه بُعدی هستند که EquipmentCriticality موجود از قبل
    // (به‌صورت متن آزاد) ثبت می‌کند (SafetyImpact/ProductionImpact/EnvironmentImpact) - هیچ
    // بُعد جدیدی (Quality/Regulatory/Redundancy) بدون الزام واقعی پروژه اضافه نشد (بند ۸).
    // مقیاس ۱ تا ۵ (Negligible..Severe)، Null یعنی «هنوز امتیاز داده نشده» - هرگز صفر جعلی.
    // ==============================================================================
    public int? SafetyScore { get; set; }
    public int? ProductionScore { get; set; }
    public int? EnvironmentScore { get; set; }

    public string? Rationale { get; set; }

    // طبق بند ۲۶: چرا این تصمیم گرفته شد - برای Supersession/Audit
    public string? ReasonForChange { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;

}

