namespace PEMS.Application.DTOs;

/// <summary>
/// Digital Equipment Passport: نمای یکپارچه‌ی یک تجهیز طبق سند راهنما —
/// Equipment Info + Engineering Documents + Vendor Data (VDR) + MR/MRQ + Maintenance History.
/// </summary>
public class EquipmentPassportDto
{
    /// <summary>استراتژی‌های نگهداری تعریف‌شده برای این تجهیز (MaintenanceStrategy.EquipmentId) - فقط خواندنی.</summary>
    public List<EquipmentStrategySummaryDto> Strategies { get; set; } = new();

    /// <summary>برنامه‌های PM فعال این تجهیز (MaintenancePlan.EquipmentId) - فقط خواندنی.</summary>
    public List<EquipmentPlanSummaryDto> Plans { get; set; } = new();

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
