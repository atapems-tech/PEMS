using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class SparePart : BaseEntity
{
    public int SparePartId { get; set; }

    public string PartNumber { get; set; } = string.Empty;

    public string PartName { get; set; } = string.Empty;

    public string? Manufacturer { get; set; }

    public string? Model { get; set; }

    public string? Unit { get; set; }

    public string? Description { get; set; }

    public decimal QuantityOnHand { get; set; }

    public decimal? MinStockLevel { get; set; }

    public decimal? ReorderPoint { get; set; }

    public string? StorageLocation { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;

    public bool IsLowStock => ReorderPoint.HasValue && QuantityOnHand <= ReorderPoint.Value;
}
