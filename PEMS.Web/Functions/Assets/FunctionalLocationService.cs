using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Assets;

public class FunctionalLocationService : IFunctionalLocationService
{
    private readonly PEMSDbContext _context;

    public FunctionalLocationService(PEMSDbContext context)
    {
        _context = context;
    }

    public async Task<List<FunctionalLocationPickerItemDto>> GetPickerListAsync()
    {
        var all = await _context.FunctionalLocations.Where(x => x.IsActive).ToListAsync();
        var byId = all.ToDictionary(x => x.FunctionalLocationId);

        return all
            .Select(x => new FunctionalLocationPickerItemDto
            {
                FunctionalLocationId = x.FunctionalLocationId,
                Code = x.Code,
                PathBreadcrumb = BuildBreadcrumb(x, byId)
            })
            .OrderBy(x => x.PathBreadcrumb)
            .ToList();
    }

    public async Task<string?> GetBreadcrumbAsync(int? functionalLocationId)
    {
        if (!functionalLocationId.HasValue) return null;

        var all = await _context.FunctionalLocations.ToListAsync();
        var byId = all.ToDictionary(x => x.FunctionalLocationId);

        return byId.TryGetValue(functionalLocationId.Value, out var node) ? BuildBreadcrumb(node, byId) : null;
    }

    private static string BuildBreadcrumb(FunctionalLocation node, Dictionary<int, FunctionalLocation> byId)
    {
        var parts = new List<string> { node.Code };
        var cursor = node.ParentId;
        var guard = 0;

        while (cursor.HasValue && byId.TryGetValue(cursor.Value, out var parent) && guard++ < 20)
        {
            parts.Insert(0, parent.Code);
            cursor = parent.ParentId;
        }

        return string.Join(" / ", parts);
    }
}
