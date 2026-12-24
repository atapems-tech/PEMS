namespace PEMS.Application.DTOs;

/// <summary>
/// طبق بخش ۱۲ سند فاز: مدل Read (نه یک لجر دوم) - همیشه از InventoryTransaction محاسبه می‌شود.
/// QualityStatus از ProductionBatch.QualityStatus می‌آید (تکرار/کپی نشده - فقط Join).
/// </summary>
public class BatchInventoryBalanceRowDto
{
    public int MaterialItemId { get; set; }
    public string MaterialCode { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public string WarehouseCode { get; set; } = string.Empty;
    public int? StorageLocationId { get; set; }
    public string? StorageLocationCode { get; set; }
    public int ProductionBatchId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public string QualityStatus { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public string? UomCode { get; set; }
}

/// <summary>
/// طبق بخش ۲۱-۲۲ سند فاز: فقط معیارهایی که تعریف‌شان امروز قطعی است - Gross/Net عمداً این‌جا
/// نیست (بند ۴ سند فاز: تصمیم کسب‌وکاری حل‌نشده، حدس زده نشده).
/// </summary>
public class OperationsReportSummaryDto
{
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public decimal TotalOutputQuantity { get; set; }
    public decimal AcceptedQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public decimal PendingQcQuantity { get; set; }
    public decimal BlockedQuantity { get; set; }
    public decimal TotalLossQuantity { get; set; }
    public decimal TotalTargetQuantity { get; set; }

    // Null یعنی هدفی برای این بازه ثبت نشده - صفر جایگزین نمی‌شود (گمراه‌کننده می‌بود)
    public decimal? VarianceQuantity => TotalTargetQuantity == 0 ? null : TotalOutputQuantity - TotalTargetQuantity;
}
