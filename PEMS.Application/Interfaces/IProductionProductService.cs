namespace PEMS.Application.Interfaces;

public sealed record ProductionProductDto(
    int ProductionProductId,
    string Code,
    string Name,
    string? Grade,
    string Category,
    string DefaultUnit,
    bool IsActive,
    string? Notes,
    DateTime CreatedDate);

public sealed record CreateProductionProductInput(
    string Code,
    string Name,
    string? Grade,
    string Category,
    string DefaultUnit,
    string? Notes);

public interface IProductionProductService
{
    Task<List<ProductionProductDto>> ListAsync(string? search = null, string? category = null, CancellationToken ct = default);
    Task<ProductionProductDto?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<ProductionProductDto> CreateAsync(CreateProductionProductInput input, CancellationToken ct = default);
}
