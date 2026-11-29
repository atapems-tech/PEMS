using Microsoft.EntityFrameworkCore;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

public sealed class ProductionPlanningService(PEMSDbContext context, IProductionRecipeService recipes) : IProductionPlanningService
{
    private static readonly string[] ActiveOrderStatuses = ["Draft", "Planned", "Released", "InProgress", "OnHold"];

    public async Task<List<WorkCenterLoadDto>> GetWorkCenterLoadAsync(DateTime fromDate, DateTime toDate, decimal hoursPerDay = 8m, CancellationToken ct = default)
    {
        if (toDate < fromDate)
            (fromDate, toDate) = (toDate, fromDate);
        if (hoursPerDay <= 0)
            hoursPerDay = 8m;

        var windowDays = Math.Max(1, (toDate.Date - fromDate.Date).Days + 1);
        var availableHours = Math.Round(windowDays * hoursPerDay, 2);

        var workCenters = await context.ProductionWorkCenters
            .AsNoTracking()
            .Where(w => w.IsActive)
            .OrderBy(w => w.Code)
            .ToListAsync(ct);

        var orders = await context.ProductionOrders
            .AsNoTracking()
            .Where(o => ActiveOrderStatuses.Contains(o.Status)
                && o.PlannedStartDate.HasValue
                && o.PlannedStartDate.Value.Date <= toDate.Date
                && (!o.PlannedFinishDate.HasValue || o.PlannedFinishDate.Value.Date >= fromDate.Date))
            .ToListAsync(ct);

        var result = new List<WorkCenterLoadDto>();
        foreach (var wc in workCenters)
        {
            var wcOrders = orders.Where(o => o.ProductionWorkCenterId == wc.ProductionWorkCenterId).ToList();
            decimal scheduledHours = 0m;
            foreach (var o in wcOrders)
            {
                var start = o.PlannedStartDate!.Value.Date < fromDate.Date ? fromDate.Date : o.PlannedStartDate.Value.Date;
                var finish = (o.PlannedFinishDate ?? o.PlannedStartDate.Value).Date;
                if (finish > toDate.Date) finish = toDate.Date;
                if (finish < start) finish = start;
                var overlapDays = (finish - start).Days + 1;
                scheduledHours += overlapDays * hoursPerDay;
            }

            scheduledHours = Math.Round(scheduledHours, 2);
            var util = availableHours > 0 ? Math.Round((scheduledHours / availableHours) * 100m, 1) : 0m;
            var status = util > 100m ? "Overloaded" : (util >= 85m ? "NearCapacity" : "Normal");

            result.Add(new WorkCenterLoadDto(
                wc.ProductionWorkCenterId,
                wc.Code,
                wc.Name,
                wcOrders.Count,
                wcOrders.Sum(o => o.PlannedQuantity),
                scheduledHours,
                availableHours,
                util,
                status));
        }

        return result;
    }

    public async Task<List<ProductionScheduleRowDto>> GetScheduleAsync(DateTime? fromDate = null, DateTime? toDate = null, int? workCenterId = null, CancellationToken ct = default)
    {
        var query = context.ProductionOrders
            .AsNoTracking()
            .Include(o => o.MaterialItem)
            .Include(o => o.Uom)
            .Include(o => o.ProductionWorkCenter)
            .Where(o => ActiveOrderStatuses.Contains(o.Status));

        if (workCenterId.HasValue)
            query = query.Where(o => o.ProductionWorkCenterId == workCenterId.Value);
        if (fromDate.HasValue)
            query = query.Where(o => !o.PlannedFinishDate.HasValue || o.PlannedFinishDate.Value.Date >= fromDate.Value.Date);
        if (toDate.HasValue)
            query = query.Where(o => !o.PlannedStartDate.HasValue || o.PlannedStartDate.Value.Date <= toDate.Value.Date);

        var items = await query
            .OrderBy(o => o.PlannedStartDate ?? DateTime.MaxValue)
            .ThenBy(o => o.OrderNumber)
            .Take(500)
            .ToListAsync(ct);

        var today = DateTime.UtcNow.Date;
        return items.Select(o =>
        {
            string health;
            if (!o.PlannedStartDate.HasValue)
                health = "Unscheduled";
            else if (o.PlannedFinishDate.HasValue && o.PlannedFinishDate.Value.Date < today)
                health = "Delayed";
            else if (o.Status == "OnHold")
                health = "AtRisk";
            else
                health = "OnTrack";

            return new ProductionScheduleRowDto(
                o.ProductionOrderId,
                o.OrderNumber,
                o.MaterialItem?.MaterialCode ?? "",
                o.MaterialItem?.Description ?? "",
                o.ProductionWorkCenter?.Code ?? "",
                o.Status,
                o.PlannedQuantity,
                o.Uom?.Code ?? "",
                o.PlannedStartDate,
                o.PlannedFinishDate,
                health);
        }).ToList();
    }

    public async Task<OrderShortageSummaryDto> CheckOrderMaterialShortageAsync(int productionOrderId, CancellationToken ct = default)
    {
        var order = await context.ProductionOrders
            .AsNoTracking()
            .Include(o => o.MaterialItem)
            .FirstOrDefaultAsync(o => o.ProductionOrderId == productionOrderId, ct);

        if (order is null)
            throw new NotFoundException($"ProductionOrder {productionOrderId} was not found.");

        var materialCode = order.MaterialItem?.MaterialCode ?? "";
        var allRecipes = await recipes.ListAsync(ct);
        var matchedRecipe = allRecipes
            .Where(r => r.IsActive && (
                string.Equals(r.ProductCode, materialCode, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(r.Code, materialCode, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.VersionNumber)
            .FirstOrDefault();

        if (matchedRecipe is null)
        {
            return new OrderShortageSummaryDto(
                order.ProductionOrderId,
                order.OrderNumber,
                false,
                false,
                0,
                "No active recipe/BOM matched this product. Soft check passed.",
                []);
        }

        var requirements = await recipes.CalculateRequirementsAsync(matchedRecipe.ProductionRecipeId, order.PlannedQuantity, ct);
        var reqCodes = requirements.Select(r => r.MaterialCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var stocks = await context.MaterialStocks
            .AsNoTracking()
            .Include(s => s.MaterialItem)
            .Where(s => s.IsActive && s.MaterialItem != null && reqCodes.Contains(s.MaterialItem.MaterialCode))
            .ToListAsync(ct);

        var availableByCode = stocks
            .GroupBy(s => s.MaterialItem!.MaterialCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => Math.Max(0m, x.OnHandQuantity - x.ReservedQuantity)), StringComparer.OrdinalIgnoreCase);

        var lines = new List<OrderMaterialShortageRowDto>();
        foreach (var req in requirements)
        {
            var available = availableByCode.TryGetValue(req.MaterialCode, out var qty) ? qty : 0m;
            var shortage = Math.Max(0m, Math.Round(req.GrossPlannedQuantity - available, 4));
            var status = shortage > 0m ? "Shortage" : "Available";
            lines.Add(new OrderMaterialShortageRowDto(
                req.MaterialCode,
                req.MaterialName,
                req.Unit,
                req.GrossPlannedQuantity,
                available,
                shortage,
                req.IsCritical,
                status));
        }

        var shortageCount = lines.Count(l => l.ShortageQuantity > 0m);
        var note = shortageCount == 0
            ? "All BOM materials are available in stock."
            : $"Soft warning: {shortageCount} material line(s) have stock shortage (override permitted for emergency runs).";

        return new OrderShortageSummaryDto(
            order.ProductionOrderId,
            order.OrderNumber,
            true,
            shortageCount > 0,
            shortageCount,
            note,
            lines);
    }
}
