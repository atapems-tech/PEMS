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
}
