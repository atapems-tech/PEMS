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

    // طبق «PEMS CMMS — Bulk Define Maintenance Strategy»: جدول FunctionalLocation کوچک است
    // (طبق ممیزی مستقیم دیتابیس: ۳۲ ردیف واقعی) - یک بارگذاری کامل + پیمایش در حافظه، دقیقاً
    // همون الگوی BuildBreadcrumb بالا که از قبل کل جدول را برای مسیر رو-به-بالا می‌خواند؛
    // این‌جا همون داده، فقط رو-به-پایین (Children) پیمایش می‌شود.
    public async Task<List<int>> GetDescendantIdsAsync(IEnumerable<int> functionalLocationIds, bool includeSelf)
    {
        var ids = functionalLocationIds?.Distinct().ToList() ?? new List<int>();
        if (ids.Count == 0) return new List<int>();

        var all = await _context.FunctionalLocations
            .Select(x => new { x.FunctionalLocationId, x.ParentId })
            .ToListAsync();

        var childrenByParent = all
            .Where(x => x.ParentId.HasValue)
            .GroupBy(x => x.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.FunctionalLocationId).ToList());

        var result = new HashSet<int>();
        var queue = new Queue<int>(ids);
        var visited = new HashSet<int>();

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current)) continue; // جلوگیری از حلقه‌ی بی‌نهایت در صورت داده‌ی نامعتبر

            if (includeSelf || !ids.Contains(current))
                result.Add(current);

            if (childrenByParent.TryGetValue(current, out var children))
                foreach (var child in children)
                    if (!visited.Contains(child))
                        queue.Enqueue(child);
        }

        return result.ToList();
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
