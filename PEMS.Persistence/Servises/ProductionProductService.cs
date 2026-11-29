using Microsoft.EntityFrameworkCore;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

public sealed class ProductionProductService(PEMSDbContext context) : IProductionProductService
{
    public async Task<List<ProductionProductDto>> ListAsync(string? search = null, string? category = null, CancellationToken ct = default)
    {
        var query = context.ProductionProducts.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            query = query.Where(p => p.Category == cat);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(p =>
                p.Code.Contains(term) ||
                p.Name.Contains(term) ||
                (p.Grade != null && p.Grade.Contains(term)));
        }

        return await query
            .OrderBy(p => p.Code)
            .Select(p => new ProductionProductDto(
                p.ProductionProductId,
                p.Code,
                p.Name,
                p.Grade,
                p.Category,
                p.DefaultUnit,
                p.IsActive,
                p.Notes,
                p.CreatedDate))
            .ToListAsync(ct);
    }

    public async Task<ProductionProductDto?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        return await context.ProductionProducts
            .AsNoTracking()
            .Where(p => p.ProductionProductId == id)
            .Select(p => new ProductionProductDto(
                p.ProductionProductId,
                p.Code,
                p.Name,
                p.Grade,
                p.Category,
                p.DefaultUnit,
                p.IsActive,
                p.Notes,
                p.CreatedDate))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ProductionProductDto> CreateAsync(CreateProductionProductInput input, CancellationToken ct = default)
    {
        var code = (input.Code ?? "").Trim();
        var name = (input.Name ?? "").Trim();
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name))
            throw new ArgumentException("Product code and name are required.");

        var exists = await context.ProductionProducts.AnyAsync(p => p.Code == code, ct);
        if (exists)
            throw new ConflictException("production_product_duplicate", $"Production product '{code}' already exists.");

        var entity = new ProductionProduct
        {
            Code = code,
            Name = name,
            Grade = input.Grade?.Trim(),
            Category = string.IsNullOrWhiteSpace(input.Category) ? "FinishedGood" : input.Category.Trim(),
            DefaultUnit = string.IsNullOrWhiteSpace(input.DefaultUnit) ? "EA" : input.DefaultUnit.Trim(),
            IsActive = true,
            Notes = input.Notes?.Trim(),
            CreatedDate = DateTime.UtcNow
        };

        context.ProductionProducts.Add(entity);
        await context.SaveChangesAsync(ct);

        return new ProductionProductDto(
            entity.ProductionProductId,
            entity.Code,
            entity.Name,
            entity.Grade,
            entity.Category,
            entity.DefaultUnit,
            entity.IsActive,
            entity.Notes,
            entity.CreatedDate);
    }
}
