namespace PEMS.Application.DTOs;

public class EquipmentDto
{
    public int EquipmentId { get; set; }
    public string TagNumber { get; set; } = "";
    public string Name { get; set; } = "";
    public string EquipmentType { get; set; } = "";
    public int ProjectId { get; set; }
    public string ProjectName { get; set; } = "";
    public int DisciplineId { get; set; }
    public string DisciplineName { get; set; } = "";
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string Status { get; set; } = "";
    public string? Description { get; set; }
    public string? Area { get; set; }
    public string? PIDNumber { get; set; }

    // طبق CMMS Production Baseline v1 بند ۷ (CMMS-01: Asset Foundation)
    public int? FunctionalLocationId { get; set; }
    public string? FunctionalLocationBreadcrumb { get; set; }
    public int? ParentEquipmentId { get; set; }
    public string? ParentEquipmentTagNumber { get; set; }
    public DateTime? InstallationDate { get; set; }
    public int ChildEquipmentCount { get; set; }

    // طبق بازنگری CMMS: کلاس بحرانی‌بودن (A/B/C) از تحلیل EquipmentCriticality، برای نمایش
    // سریع روی پاسپورت تجهیز
    public string? CriticalityClass { get; set; }
    public int? PIDDocumentId { get; set; }
    public string? CalibrationStatus { get; set; }
    public int DocumentsCount { get; set; }
    public int VDRItemsCount { get; set; }
    public int MRCount { get; set; }
    public int WorkRequestsCount { get; set; }
    public int WorkOrdersCount { get; set; }
    public int NCRCount { get; set; }
    public int MOCCount { get; set; }
    public int TQCount { get; set; }
}

/// <summary>
/// Digital Equipment Passport: نمای یکپارچه‌ی یک تجهیز طبق سند راهنما —
/// Equipment Info + Engineering Documents + Vendor Data (VDR) + MR/MRQ + Maintenance History.
/// </summary>
public class EquipmentPassportDto
{
    public EquipmentDto Equipment { get; set; } = new();

    public List<MRDto> RelatedMRs { get; set; } = new();

    /// <summary>استراتژی‌های نگهداری تعریف‌شده برای این تجهیز (MaintenanceStrategy.EquipmentId) - فقط خواندنی.</summary>
    public List<EquipmentStrategySummaryDto> Strategies { get; set; } = new();

    /// <summary>برنامه‌های PM فعال این تجهیز (MaintenancePlan.EquipmentId) - فقط خواندنی.</summary>
    public List<EquipmentPlanSummaryDto> Plans { get; set; } = new();

    // طبق فاز ۳ نقشه‌راه معماری: تعمیق محوریت Asset - تاریخچه‌ی کامل تجهیز شامل NCR، MOC، TQ/TSR/RFI
    public List<RelationshipNodeDto> NonConformanceReports { get; set; } = new();
    public List<RelationshipNodeDto> TechnicalQueries { get; set; } = new();

    // رابطه‌های پیشنهادی‌ای که Relationship Explorer پیدا کرده ولی هنوز کاربر تاییدشان
    // نکرده - طبق درخواست: "تمام اطلاعات ثبت‌شده برای تشخیص رابطه استفاده شود"
    public List<RelationshipNodeDto> SuggestedLinks { get; set; } = new();

    // طبق «PEMS — Equipment Passport Audit & CBM» فاز ۱ ممیزی §2/§5-1: پایش وضعیت (نقاط پایش،
    // استراتژی CBM، سررسید، یافته‌های باز) باید همین‌جا هم دیده شود، نه فقط از صفحه‌ی جدای
    // Reliability/ConditionMonitoring. null یعنی این تجهیز هیچ نقطه‌ی پایشی ندارد.
    public ConditionMonitoringPassportSummaryDto? ConditionMonitoring { get; set; }
}

public class EquipmentStrategySummaryDto
{
    public int MaintenanceStrategyId { get; set; }
    public string StrategyType { get; set; } = "";
    public string RecommendedTriggerType { get; set; } = "";
    public string? Frequency { get; set; }
    public string ConsequenceCategory { get; set; } = "";
}

public class EquipmentPlanSummaryDto
{
    public int MaintenancePlanId { get; set; }
    public string PlanNumber { get; set; } = "";
    public string Title { get; set; } = "";
    public string TriggerType { get; set; } = "";
    public int? IntervalDays { get; set; }
    public DateTime? LastExecutionDate { get; set; }
    public DateTime? NextDueDate { get; set; }
}
