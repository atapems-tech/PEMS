using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaterialItem : BaseEntity
{
    public int MaterialItemId { get; set; }

    public string MaterialCode { get; set; } = string.Empty;

    public string? MaterialType { get; set; }

    public string Description { get; set; } = string.Empty;

    public string? LongDescription { get; set; }

    public int? CategoryId { get; set; }
    public MaterialCategory? Category { get; set; }

    public int? DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public int? UomId { get; set; }
    public MaterialUOM? Uom { get; set; }

    public string? Manufacturer { get; set; }

    public string? ManufacturerPartNumber { get; set; }

    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    public string? Specification { get; set; }

    public string? Model { get; set; }

    public string? Size { get; set; }

    public string? MaterialGrade { get; set; }

    public bool IsSerialized { get; set; }

    public bool IsBatchControlled { get; set; }

    public bool IsStockItem { get; set; } = true;

    public bool IsCritical { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
