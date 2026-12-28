using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ProductionRecipeItem : BaseEntity
{
    public int ProductionRecipeItemId { get; set; }
    public int ProductionRecipeId { get; set; }
    public int SequenceNo { get; set; } = 10;
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string ItemType { get; set; } = "Input"; // Input, CoProduct, ByProduct
    public decimal StandardQuantityPerBase { get; set; }
    public string Unit { get; set; } = "KG";
    public decimal ScrapAllowancePercent { get; set; }
    public bool IsCritical { get; set; }
    public string? Notes { get; set; }

    public ProductionRecipe ProductionRecipe { get; set; } = null!;
}
