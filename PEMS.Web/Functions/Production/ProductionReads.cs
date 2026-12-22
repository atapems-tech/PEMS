using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Production;

public sealed record ProductionRunVarianceRow(string MaterialCode, string MaterialName, string Unit, decimal PlannedGrossQuantity, decimal ActualInputQuantity, decimal? VarianceQuantity, decimal? VariancePercent, string Status);


// SCRUM-1250 (ERP round 1): orders, runs, batches and their rows are models now (production.order, production.run, ...). What is left here are the planning reads that still need engine parts:
// the run variance, the schedule, the work center load, the shortage check, OEE, and the check of the recipe create.
/// <summary>SCRUM-737, 738, 739, 564: the read side of Production screens, Product Catalog, Recipe/BOM, and Planning/Capacity operations.</summary>
public sealed class ProductionReads(IProductionRecipeService recipes, IProductionPlanningService planning, PEMSDbContext context)
{
    private static (string Material, string Unit) VarianceKey(string? material, string? unit) => ((material ?? "").Trim().ToUpperInvariant(), (unit ?? "").Trim().ToUpperInvariant());

    /// <summary>
    /// SCRUM-898: planned against consumed, one row per material and unit. A material the recipe names on several lines is compared once, its whole consumption against the combined requirement.
    /// An input recorded without a unit is in the stock unit of its material. Units are never added together or converted: when a planned material was also consumed in a unit the recipe does not
    /// plan it in, its rows have no variance and the status <c>UnitMismatch</c>.
    /// </summary>
    [PEMS.Application.Common.PemsOperation("Production", "RunVariance", "Production.View")]
    public async Task<List<ProductionRunVarianceRow>> RunVarianceAsync(int id)
    {
        var run = await context.ProductionRuns.AsNoTracking().Where(r => r.ProductionRunId == id)
            .Select(r => new
            {
                MaterialCode = r.ProductionOrder != null && r.ProductionOrder.MaterialItem != null ? r.ProductionOrder.MaterialItem.MaterialCode : "",
                PlannedQuantity = r.ProductionOrder != null ? r.ProductionOrder.PlannedQuantity : 0m,
                TotalOutputQuantity = r.Outputs.Sum(o => (decimal?)o.Quantity) ?? 0m,
            }).FirstOrDefaultAsync();
        if (run is null) return [];

        var actuals = (await context.ProductionInputs.AsNoTracking().Where(i => i.ProductionRunId == id)
                .Select(i => new { MaterialCode = i.MaterialItem != null ? i.MaterialItem.MaterialCode : "", Unit = i.Uom != null ? i.Uom.Code : "", i.Quantity }).ToListAsync())
            .GroupBy(i => VarianceKey(i.MaterialCode, i.Unit))
            .ToDictionary(g => g.Key, g => (g.First().MaterialCode, g.First().Unit, Quantity: g.Sum(x => x.Quantity)));

        var allRecipes = await recipes.ListAsync();
        var matchedRecipe = allRecipes
            .Where(r => r.IsActive && (
                string.Equals(r.ProductCode, run.MaterialCode, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(r.Code, run.MaterialCode, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.VersionNumber)
            .FirstOrDefault();

        var rows = new List<ProductionRunVarianceRow>();
        var plannedMaterials = new HashSet<string>(StringComparer.Ordinal);
        var mismatched = new HashSet<string>(StringComparer.Ordinal);

        if (matchedRecipe is not null)
        {
            var targetQty = run.TotalOutputQuantity > 0
                ? run.TotalOutputQuantity
                : (run.PlannedQuantity > 0 ? run.PlannedQuantity : matchedRecipe.BaseOutputQuantity);

            var requirements = await recipes.CalculateRequirementsAsync(matchedRecipe.ProductionRecipeId, targetQty);
            var plannedLines = requirements.GroupBy(r => VarianceKey(r.MaterialCode, r.Unit)).ToList();
            var plannedKeys = plannedLines.Select(g => g.Key).ToHashSet();
            plannedMaterials.UnionWith(plannedKeys.Select(k => k.Material));
            mismatched.UnionWith(actuals.Keys.Where(k => plannedMaterials.Contains(k.Material) && !plannedKeys.Contains(k)).Select(k => k.Material));

            foreach (var line in plannedLines)
            {
                var first = line.First();
                var planned = line.Sum(r => r.GrossPlannedQuantity);
                var actual = actuals.TryGetValue(line.Key, out var consumed) ? consumed.Quantity : 0m;
                actuals.Remove(line.Key);
                if (mismatched.Contains(line.Key.Material))
                {
                    rows.Add(new ProductionRunVarianceRow(first.MaterialCode, first.MaterialName, first.Unit, planned, actual, null, null, "UnitMismatch"));
                    continue;
                }

                var variance = Math.Round(actual - planned, 4);
                decimal? pct = planned > 0
                    ? Math.Round((variance / planned) * 100m, 2)
                    : null;
                var status = variance == 0m ? "OnTarget" : (variance > 0m ? "Over" : "Under");
                rows.Add(new ProductionRunVarianceRow(first.MaterialCode, first.MaterialName, first.Unit, planned, actual, variance, pct, status));
            }
        }

        // what is left was consumed outside the plan: a material the recipe does not name, or a planned material in a unit it does not plan
        foreach (var (key, consumed) in actuals)
        {
            rows.Add(plannedMaterials.Contains(key.Material)
                ? new ProductionRunVarianceRow(consumed.MaterialCode, consumed.MaterialCode, consumed.Unit, 0m, consumed.Quantity, null, null, "UnitMismatch")
                : new ProductionRunVarianceRow(consumed.MaterialCode, consumed.MaterialCode, consumed.Unit, 0m, consumed.Quantity, consumed.Quantity, null, "Unplanned"));
        }

        return rows;
    }

    [PEMS.Application.Common.PemsOperation("Production", "Schedule", "Production.View")]
    public Task<List<ProductionScheduleRowDto>> ScheduleAsync(DateTime? from = null, DateTime? to = null, int? workCenterId = null)
        => planning.GetScheduleAsync(from, to, workCenterId);

    [PEMS.Application.Common.PemsOperation("Production", "WorkCenterLoad", "Production.View")]
    public Task<List<WorkCenterLoadDto>> WorkCenterLoadAsync(DateTime? from = null, DateTime? to = null)
    {
        var start = (from ?? DateTime.UtcNow.Date).Date;
        var end = (to ?? start.AddDays(13)).Date;
        return planning.GetWorkCenterLoadAsync(start, end);
    }

    [PEMS.Application.Common.PemsOperation("Production", "OrderShortageCheck", "Production.View")]
    public async Task<List<OrderMaterialShortageRowDto>> OrderShortageCheckAsync(int id)
        => (await planning.CheckOrderMaterialShortageAsync(id)).Lines;

    [PEMS.Application.Common.PemsOperation("Production", "Oee", "Production.View")]
    public Task<List<WorkCenterOeeRowDto>> OeeAsync(DateTime? from = null, DateTime? to = null, int? workCenterId = null)
    {
        var end = (to ?? DateTime.UtcNow.Date).Date;
        var start = (from ?? end.AddDays(-29)).Date;
        return planning.GetOeeSummaryAsync(start, end, workCenterId);
    }

    /// <summary>Robust DEC B2 (SCRUM-1072): recipe create runs on entity.create; the one rule the entity layer cannot say stays here as its validation operation (SCRUM-774): a catalog product, when given, is active.</summary>
    [PEMS.Application.Common.PemsOperation("ProductionRecipe", "ValidateCreate", "Production.Create")]
    public async Task<(bool Success, string? Error)> ValidateRecipeCreateAsync(int? productionProductId = null)
        => productionProductId is not int productId || await context.ProductionProducts.AsNoTracking().AnyAsync(p => p.ProductionProductId == productId && p.IsActive)
            ? (true, null)
            : (false, "The selected production product is not active or valid.");
}
