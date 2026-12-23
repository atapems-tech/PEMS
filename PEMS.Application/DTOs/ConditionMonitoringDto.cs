namespace PEMS.Application.DTOs;

public class ConditionMonitoringPointDto
{
    public int ConditionMonitoringPointId { get; set; }
    public int EquipmentId { get; set; }
    public string? EquipmentTagNumber { get; set; }
    public string VariableType { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal? AlarmThresholdLow { get; set; }
    public decimal? AlarmThresholdHigh { get; set; }
    public int ReadingCount { get; set; }
    public DateTime? LastReadingDate { get; set; }
    public decimal? LastValue { get; set; }
    public bool LastReadingIsAlarm { get; set; }
    public int? LastReadingId { get; set; }

    // طبق «PEMS — Standards-Based Mechanical Equipment Passport & Condition Monitoring» فاز ۵
    public int? EvaluationProfileId { get; set; }
    public string? EvaluationProfileCode { get; set; }
    // Normal, Warning, Alarm, Critical, NotEvaluated - از خودِ آخرین ConditionReading خوانده می‌شود
    // (منجمدشده در لحظه‌ی ثبت)، نه دوباره‌محاسبه‌شده این‌جا.
    public string LastReadingEvaluationStatus { get; set; } = "NotEvaluated";
}

/// <summary>
/// طبق «PEMS — Equipment Passport Audit & CBM» فاز ۱ ممیزی §2/§5-1: خلاصه‌ی پایش وضعیت برای
/// نمایش داخل تب Equipment/Details - جزئیات کامل همچنان روی Reliability/ConditionMonitoring
/// و Finding/Index می‌مانند (دقیقاً همون الگوی Instrument/MechanicalEquipment summary بالا).
/// </summary>
public class ConditionMonitoringPassportSummaryDto
{
    public int PointCount { get; set; }
    public int OpenFindingCount { get; set; }
    public List<ConditionMonitoringPointDto> Points { get; set; } = new();

    // از MaintenanceStrategy(StrategyType="CBM").ConditionMonitoringPointId → MaintenancePlan
    // می‌آید - این صفحه چیزی را دوباره محاسبه نمی‌کند، فقط زنجیره‌ی موجود را نمایش می‌دهد.
    public bool HasCbmStrategy { get; set; }
    public DateTime? NextDueDate { get; set; }
}
