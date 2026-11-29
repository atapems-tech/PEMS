using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>
/// Operations-owned Product Catalog (ISA-95): manufactured products (FinishedGood, Intermediate, ByProduct)
/// distinct from Warehouse/Inventory MaterialItems.
/// </summary>
public class ProductionProduct : BaseEntity
{
    public int ProductionProductId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Grade { get; set; }
    public string Category { get; set; } = "FinishedGood"; // FinishedGood, Intermediate, ByProduct
    public string DefaultUnit { get; set; } = "EA";
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}
