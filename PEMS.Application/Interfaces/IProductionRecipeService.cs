namespace PEMS.Application.Interfaces;

public sealed record ProductionRecipeDto(
    int ProductionRecipeId,
    string Code,
    string Name,
    string? ProductCode,
    string? ProductName,
    int VersionNumber,
    string ManufacturingMode,
    decimal BaseOutputQuantity,
    string BaseOutputUnit,
    bool IsActive,
    string? Notes,
    int ItemCount,
    int? ProductionProductId = null,
    string? CatalogProduct = null);

public sealed record ProductionRequirementRowDto(
    string MaterialCode,
    string MaterialName,
    string ItemType,
    string Unit,
    decimal NetPlannedQuantity,
    decimal GrossPlannedQuantity,
    bool IsCritical);

public interface IProductionRecipeService
{
    Task<List<ProductionRecipeDto>> ListAsync(CancellationToken ct = default);
    Task<List<ProductionRequirementRowDto>> CalculateRequirementsAsync(int recipeId, decimal targetOutputQuantity, CancellationToken ct = default);
}
