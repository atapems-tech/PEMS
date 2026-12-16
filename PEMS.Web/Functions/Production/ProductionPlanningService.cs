using Microsoft.EntityFrameworkCore;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Production;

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

    public async Task<List<WorkCenterOeeRowDto>> GetOeeSummaryAsync(DateTime fromDate, DateTime toDate, int? workCenterId = null, CancellationToken ct = default)
    {
        if (toDate < fromDate)
            (fromDate, toDate) = (toDate, fromDate);

        var windowEnd = toDate.Date.AddDays(1);
        var wcQuery = context.ProductionWorkCenters.AsNoTracking().Where(w => w.IsActive);
        if (workCenterId.HasValue)
            wcQuery = wcQuery.Where(w => w.ProductionWorkCenterId == workCenterId.Value);
        var workCenters = await wcQuery.OrderBy(w => w.Code).ToListAsync(ct);

        var runs = await context.ProductionRuns
            .AsNoTracking()
            .Include(r => r.ProductionOrder)
            .Include(r => r.Outputs)
            .Include(r => r.Losses)
            .Where(r => r.StartDate.HasValue && r.StartDate.Value >= fromDate.Date && r.StartDate.Value < windowEnd)
            .ToListAsync(ct);

        var runIds = runs.Select(r => r.ProductionRunId).ToList();
        var downtimes = await context.ProductionDowntimeEvents
            .AsNoTracking()
            .Where(d => runIds.Contains(d.ProductionRunId))
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        var rows = new List<WorkCenterOeeRowDto>();

        foreach (var wc in workCenters)
        {
            var wcRuns = runs.Where(r => (r.ProductionWorkCenterId ?? r.ProductionOrder?.ProductionWorkCenterId) == wc.ProductionWorkCenterId).ToList();
            if (wcRuns.Count == 0)
            {
                rows.Add(new WorkCenterOeeRowDto(wc.ProductionWorkCenterId, wc.Code, wc.Name, 0, 0m, 0m, 0m, 0m, null, 0m, null, 0m, null, "NoData"));
                continue;
            }

            var wcRunIds = wcRuns.Select(r => r.ProductionRunId).ToHashSet();
            decimal plannedMinutes = 0m;
            foreach (var r in wcRuns)
            {
                var start = r.StartDate!.Value;
                var end = r.EndDate ?? now;
                if (end > start)
                    plannedMinutes += (decimal)(end - start).TotalMinutes;
            }

            decimal downtimeMinutes = 0m;
            foreach (var d in downtimes.Where(x => wcRunIds.Contains(x.ProductionRunId)))
            {
                var end = d.EndTime ?? now;
                if (end > d.StartTime)
                    downtimeMinutes += (decimal)(end - d.StartTime).TotalMinutes;
            }

            var goodOutput = wcRuns.SelectMany(r => r.Outputs).Sum(o => o.Quantity);
            var totalLoss = wcRuns.SelectMany(r => r.Losses).Sum(l => l.Quantity);
            var plannedQty = wcRuns.Where(r => r.ProductionOrder != null).Select(r => r.ProductionOrder!).DistinctBy(o => o.ProductionOrderId).Sum(o => o.PlannedQuantity);

            var availability = plannedMinutes > 0m
                ? Math.Clamp(Math.Round(((plannedMinutes - downtimeMinutes) / plannedMinutes) * 100m, 1), 0m, 100m)
                : 0m;

            var totalProduced = goodOutput + totalLoss;
            var primaryOutput = wcRuns.SelectMany(r => r.Outputs).Where(o => o.OutputClassification == "Primary").Sum(o => o.Quantity);   // the order is for the primary product; by-products do not fill it
            decimal? orderAttainment = plannedQty > 0m ? Math.Round((primaryOutput / plannedQty) * 100m, 1) : null;

            var quality = totalProduced > 0m
                ? Math.Clamp(Math.Round((goodOutput / totalProduced) * 100m, 1), 0m, 100m)
                : 0m;

            // SCRUM-899: Performance is the actual rate against an approved theoretical rate (architecture spec, section AG). Neither the recipe nor the work center stores one, so Performance
            // and OEE are unavailable; the share of the order that was made says nothing about the rate and is reported on its own.
            rows.Add(new WorkCenterOeeRowDto(
                wc.ProductionWorkCenterId,
                wc.Code,
                wc.Name,
                wcRuns.Count,
                Math.Round(plannedMinutes, 1),
                Math.Round(downtimeMinutes, 1),
                Math.Round(goodOutput, 2),
                Math.Round(totalLoss, 2),
                orderAttainment,
                availability,
                null,
                quality,
                null,
                "Unavailable"));
        }

        return rows;
    }
}
