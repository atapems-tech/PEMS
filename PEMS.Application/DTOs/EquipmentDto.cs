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
    public List<ChildEquipmentSummaryDto> ChildEquipments { get; set; } = new();
    public string? ChildEquipmentsJson { get; set; }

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

public class ChildEquipmentSummaryDto
{
    public int EquipmentId { get; set; }
    public string TagNumber { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>
/// Digital Equipment Passport: نمای یکپارچه‌ی یک تجهیز طبق سند راهنما —
/// Equipment Info + Engineering Documents + Vendor Data (VDR) + MR/MRQ + Maintenance History.
/// </summary>
public class EquipmentPassportDto
{
    public EquipmentDto Equipment { get; set; } = new();

    public List<EngineeringDocumentDto> Documents { get; set; } = new();

    public List<VDRItemDto> VDRItems { get; set; } = new();

    public List<MRDto> RelatedMRs { get; set; } = new();

    /// <summary>Work Orderهای اجراشده‌ی این تجهیز (فقط خواندنی) - جدا از درخواست‌ها.</summary>
    public List<WorkOrderSummaryDto> WorkOrders { get; set; } = new();

    /// <summary>
    /// Maintenance History = درخواست‌های کار (Work Request) ثبت‌شده برای این تجهیز (مستقیم یا از طریق
    /// Asset همین تجهیز). Work Order فقط از مسیر رسمی Work Request → ConvertToWorkOrder ساخته می‌شود.
    /// </summary>
    public List<WorkRequestSummaryDto> WorkRequests { get; set; } = new();

    /// <summary>استراتژی‌های نگهداری تعریف‌شده برای این تجهیز (MaintenanceStrategy.EquipmentId) - فقط خواندنی.</summary>
    public List<EquipmentStrategySummaryDto> Strategies { get; set; } = new();

    /// <summary>برنامه‌های PM فعال این تجهیز (MaintenancePlan.EquipmentId) - فقط خواندنی.</summary>
    public List<EquipmentPlanSummaryDto> Plans { get; set; } = new();

    // طبق درخواست: کلیک روی شماره P&ID باید مستقیم به مدرک مهندسی متناظر منتقل کند
    public EngineeringDocumentDto? PIDDocument { get; set; }

    // طبق فاز ۳ نقشه‌راه معماری: تعمیق محوریت Asset - تاریخچه‌ی کامل تجهیز شامل NCR، MOC، TQ/TSR/RFI
    public List<RelationshipNodeDto> NonConformanceReports { get; set; } = new();
    public List<RelationshipNodeDto> MOCs { get; set; } = new();
    public List<RelationshipNodeDto> TechnicalQueries { get; set; } = new();

    // رابطه‌های پیشنهادی‌ای که Relationship Explorer پیدا کرده ولی هنوز کاربر تاییدشان
    // نکرده - طبق درخواست: "تمام اطلاعات ثبت‌شده برای تشخیص رابطه استفاده شود"
    public List<RelationshipNodeDto> SuggestedLinks { get; set; } = new();

    // طبق درخواست: شناسنامه‌ی ابزاردقیق (در صورت وجود) باید بخشی از همین صفحه باشد، نه فقط
    // در صفحه‌ی جدای Instrument/Passport. null یعنی این تجهیز پروفایل ابزاردقیق ندارد.
    public InstrumentPassportSummaryDto? Instrument { get; set; }

    // طبق PEMS_CMMS_ARCHITECTURE.md: چرخه‌عمر CMMS این تجهیز (در صورت وجود Asset)، دقیقاً
    // مثل الگوی Instrument بالا - جزئیات کامل روی صفحه‌ی اختصاصی Asset/Details.
    public AssetSummaryDto? Asset { get; set; }

    // طبق «PEMS — Standards-Based Mechanical Equipment Passport & Condition Monitoring» فاز ۳:
    // دقیقاً همون الگوی Instrument بالا - جزئیات کامل روی صفحه‌ی اختصاصی MechanicalEquipment/Passport.
    public MechanicalEquipmentPassportSummaryDto? MechanicalEquipment { get; set; }

    // طبق «PEMS — Equipment Passport Audit & CBM» فاز ۱ ممیزی §2/§5-1: پایش وضعیت (نقاط پایش،
    // استراتژی CBM، سررسید، یافته‌های باز) باید همین‌جا هم دیده شود، نه فقط از صفحه‌ی جدای
    // Reliability/ConditionMonitoring. null یعنی این تجهیز هیچ نقطه‌ی پایشی ندارد.
    public ConditionMonitoringPassportSummaryDto? ConditionMonitoring { get; set; }
}

/// <summary>
/// خلاصه‌ی پاسپورت ابزاردقیق برای نمایش داخل تب Equipment/Details - جزئیات کامل + ثبت کالیبراسیون
/// + چاپ همچنان روی صفحه‌ی اختصاصی Instrument/Passport می‌مانند تا آن صفحه‌ی تست‌شده دست‌نخورده بماند.
/// </summary>
public class InstrumentPassportSummaryDto
{
    public int InstrumentId { get; set; }
    public string InstrumentType { get; set; } = "";
    public string? LoopNumber { get; set; }
    public string? System { get; set; }
    public string? SignalClass { get; set; }
    public string? ProcessVariable { get; set; }
    public decimal? RangeMin { get; set; }
    public decimal? RangeMax { get; set; }
    public string? Unit { get; set; }
    public string? OutputSignal { get; set; }
    public string? HazardousArea { get; set; }
    public string? ExProtection { get; set; }
    public string? SIL { get; set; }
    public string? JunctionBox { get; set; }
    public string? MarshallingCabinet { get; set; }
    public string? CableNumber { get; set; }
    public string? IOCardChannel { get; set; }
    public string? SystemCabinet { get; set; }
    public int? CalibrationInterval { get; set; }
    public DateTime? LastCalibrationDate { get; set; }
    public DateTime? NextCalibrationDue { get; set; }
    public string CalibrationStatus { get; set; } = "Unknown";
    public DateTime? LastMaintenanceDate { get; set; }
    public DateTime? NextMaintenanceDue { get; set; }
    public string CurrentStatus { get; set; } = "";
}

/// <summary>
/// خلاصه‌ی پاسپورت مکانیکال برای نمایش داخل تب Equipment/Details - جزئیات کامل + ویرایش
/// همچنان روی صفحه‌ی اختصاصی MechanicalEquipment/Passport می‌مانند (طبق الگوی Instrument بالا).
/// فیلدهای Rotating/Static فقط وقتی پر می‌شوند که زیررده‌ی متناظر ثبت شده باشد (بند ۲ ممیزی).
/// </summary>
public class MechanicalEquipmentPassportSummaryDto
{
    public int MechanicalEquipmentId { get; set; }
    public string TagNumber { get; set; } = "";
    public string EquipmentType { get; set; } = "";
    public decimal? DesignPressure { get; set; }
    public decimal? DesignTemperature { get; set; }
    public decimal? OperatingPressure { get; set; }
    public decimal? OperatingTemperature { get; set; }
    public string? Material { get; set; }
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }

    // Rotating, Static, Unclassified
    public string SubType { get; set; } = "Unclassified";

    // فقط وقتی SubType == "Rotating"
    public decimal? FlowRate { get; set; }
    public decimal? Head { get; set; }
    public int? SpeedRPM { get; set; }
    public decimal? RotatingPowerKW { get; set; }
    public string? DriverType { get; set; }

    // فقط وقتی SubType == "Static"
    public decimal? Volume { get; set; }
    public string? Orientation { get; set; }
    public string? CodeStandard { get; set; }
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

public class WorkRequestSummaryDto
{
    public int WorkRequestId { get; set; }
    public string RequestNumber { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "";
    public string Priority { get; set; } = "";
    public DateTime RequestedDate { get; set; }
    public int? LinkedWorkOrderId { get; set; }
    public string? LinkedWorkOrderNo { get; set; }
}

public class WorkOrderSummaryDto
{
    public int WorkOrderId { get; set; }
    public string? WorkOrderNo { get; set; }
    public string? Description { get; set; }
    public string Status { get; set; } = "";
    public DateTime? CreatedDate { get; set; }
}
