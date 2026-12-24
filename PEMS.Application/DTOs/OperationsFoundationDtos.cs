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
