namespace PEMS.Domain.Entities;

/// <summary>What production consumed, apart from InventoryTransaction, the event of the stock. Rows are only added, never edited or deleted.
/// Production is not posted to the stock by itself: InventoryTransactionId stays null until the user posts it in a separate step.</summary>
public class ProductionInput
{
    public int ProductionInputId { get; set; }

    public int ProductionRunId { get; set; }
    public ProductionRun? ProductionRun { get; set; }

    public int MaterialItemId { get; set; }
    public MaterialItem? MaterialItem { get; set; }

    public decimal Quantity { get; set; }

    public int? UomId { get; set; }
    public MaterialUOM? Uom { get; set; }

    // قلاب ژنالوژی (فاز ۱ فقط رابطه؛ بدون موتور ژنالوژی کامل) - اگر ماده‌ی مصرفی خودش خروجیِ
    // یک بچ تولید قبلی بوده (مثلاً محصول میانی)
    public int? SourceProductionBatchId { get; set; }
    public ProductionBatch? SourceProductionBatch { get; set; }

    public int? InventoryTransactionId { get; set; }
    public InventoryTransaction? InventoryTransaction { get; set; }

    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public DateTime TransactionDate { get; set; } = DateTime.Now;

    public string? Notes { get; set; }
}
