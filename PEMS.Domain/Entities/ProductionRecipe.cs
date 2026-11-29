using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>
/// PPC Stage 1: Master Recipe / Bill of Materials header supporting Process, Discrete, and Hybrid manufacturing modes (ISA-95).
/// </summary>
public class ProductionRecipe : BaseEntity
{
    public int ProductionRecipeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? ProductionProductId { get; set; }
    public ProductionProduct? ProductionProduct { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
    public int VersionNumber { get; set; } = 1;
    public string ManufacturingMode { get; set; } = "Hybrid"; // Process, Discrete, Hybrid
    public decimal BaseOutputQuantity { get; set; } = 1m;
    public string BaseOutputUnit { get; set; } = "EA";
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    public ICollection<ProductionRecipeItem> Items { get; set; } = new List<ProductionRecipeItem>();
}
