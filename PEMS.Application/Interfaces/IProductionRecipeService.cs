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

public sealed record ProductionRecipeItemDto(
    int ProductionRecipeItemId,
    int ProductionRecipeId,
    int SequenceNo,
    string MaterialCode,
    string MaterialName,
    string ItemType,
    decimal StandardQuantityPerBase,
    string Unit,
    decimal ScrapAllowancePercent,
    bool IsCritical,
    string? Notes);

public sealed record ProductionRequirementRowDto(
    string MaterialCode,
    string MaterialName,
    string ItemType,
    string Unit,
    decimal NetPlannedQuantity,
    decimal GrossPlannedQuantity,
    bool IsCritical);

public sealed record CreateProductionRecipeInput(
    string Code,
    string Name,
    string? ProductCode,
    string? ProductName,
    int VersionNumber,
    string ManufacturingMode,
    decimal BaseOutputQuantity,
    string BaseOutputUnit,
    string? Notes,
    int? ProductionProductId = null);

public sealed record AddProductionRecipeItemInput(
    int ProductionRecipeId,
    int SequenceNo,
    string MaterialCode,
    string MaterialName,
    string ItemType,
    decimal StandardQuantityPerBase,
    string Unit,
    decimal ScrapAllowancePercent,
    bool IsCritical,
    string? Notes);

public interface IProductionRecipeService
{
    Task<List<ProductionRecipeDto>> ListAsync(CancellationToken ct = default);
    Task<ProductionRecipeDto?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<List<ProductionRecipeItemDto>> GetItemsAsync(int recipeId, CancellationToken ct = default);
    Task<ProductionRecipeDto> CreateAsync(CreateProductionRecipeInput input, CancellationToken ct = default);
    Task<ProductionRecipeItemDto> AddItemAsync(AddProductionRecipeItemInput input, CancellationToken ct = default);
    Task<List<ProductionRequirementRowDto>> CalculateRequirementsAsync(int recipeId, decimal targetOutputQuantity, CancellationToken ct = default);
}
