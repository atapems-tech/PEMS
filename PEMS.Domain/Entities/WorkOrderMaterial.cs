namespace PEMS.Domain.Entities;

public class WorkOrderMaterial
{
    public int WorkOrderMaterialId { get; set; }

    public int WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }

    public int MaterialItemId { get; set; }
    public MaterialItem? MaterialItem { get; set; }

    public decimal RequiredQuantity { get; set; }

    public int? UomId { get; set; }
    public MaterialUOM? Uom { get; set; }

    public string SupplyCode { get; set; } = WorkOrderMaterialSupplyCodes.Stock;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public static class WorkOrderMaterialSupplyCodes
{
    public const string Stock = "Stock";

    /// <summary>One-time, non-stock or service need: bought for the work order, never netted against stock.</summary>
    public const string DirectPurchase = "DirectPurchase";

    public static readonly IReadOnlyList<string> All = new[] { Stock, DirectPurchase };

    public static bool IsValid(string? code) => code != null && All.Contains(code);
}
