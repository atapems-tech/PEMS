using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Production;

public sealed record ProductionSummaryRow(int ActiveOrderCount, int ReleasedOrderCount, int ActiveRunCount, int HeldRunCount, decimal TodaysOutputQuantity, decimal TodaysLossQuantity, int UnresolvedReconciliationIssueCount);
public sealed record ProductionOrderRow(int ProductionOrderId, string OrderNumber, string MaterialCode, string MaterialDescription, decimal PlannedQuantity, string Uom, string Status, string WorkCenter, DateTime? PlannedStartDate, DateTime? PlannedFinishDate, int RunCount);
public sealed record ProductionOrderHeadRow(int ProductionOrderId, string OrderNumber, string Material, decimal PlannedQuantity, string Uom, string Status, string WorkCenter, string Equipment, string Responsible, DateTime? PlannedStartDate, DateTime? PlannedFinishDate,
    DateTime? ActualStartDate, DateTime? ActualFinishDate, string Notes, string HoldReason, string CancellationReason, string CreatedBy, DateTime CreatedDate, string? CatalogProduct = null);
public sealed record ProductionRunRow(int ProductionRunId, string OrderNumber, string RunNumber, string Status, DateTime? StartDate, DateTime? EndDate, decimal TotalOutputQuantity, decimal TotalLossQuantity);
public sealed record ProductionRunHeadRow(int ProductionRunId, int ProductionOrderId, string OrderNumber, string Material, string RunNumber, string Status, DateTime? StartDate, DateTime? EndDate, string WorkCenter, string Equipment, string Operator, string Shift, string Notes, string HoldReason,
    bool IsComparable, string ReconciliationNote, decimal TotalInput, decimal TotalOutput, decimal TotalLoss, decimal? Difference);
public sealed record ProductionBatchRow(int ProductionBatchId, string BatchNumber, int ProductionOrderId, string OrderNumber, int ProductionRunId, string RunNumber, string Material, decimal Quantity, string Uom, DateTime ProducedDate, string QualityStatus,
    string QualityStatusReason, DateTime? QualityStatusChangedDate, string QualityStatusChangedBy, string Notes);
public sealed record ProductionRunVarianceRow(string MaterialCode, string MaterialName, string Unit, decimal PlannedGrossQuantity, decimal ActualInputQuantity, decimal VarianceQuantity, decimal? VariancePercent, string Status);


// The production screens (SCRUM-737, 738, 739) as read operations: the dashboard (counts, active orders, recent batches and losses), the order list and details with its runs, the run details (inputs, outputs, losses, events,
// reconciliation) and the batch details, with the choices of the forms. The commands are the service operations (ProductionOrder and ProductionRun models). Every read needs Production.View.
/// <summary>SCRUM-737, 738, 739, 564: the read side of Production screens, Product Catalog, Recipe/BOM, and Planning/Capacity operations.</summary>
public sealed class ProductionReads(IProductionOrderService orders, IProductionRunService runs, IProductionRecipeService recipes, IProductionPlanningService planning, PEMSDbContext context)
{
    private static ProductionOrderRow Row(ProductionOrderListDto o) => new(o.ProductionOrderId, o.OrderNumber, o.MaterialCode, o.MaterialDescription, o.PlannedQuantity, o.UomCode ?? "", o.Status, o.WorkCenterCode, o.PlannedStartDate, o.PlannedFinishDate, o.RunCount);
    private static ProductionBatchRow Row(ProductionBatchDto b) => new(b.ProductionBatchId, b.BatchNumber, b.ProductionOrderId, b.OrderNumber, b.ProductionRunId, b.RunNumber, b.MaterialCode + " " + b.MaterialDescription, b.Quantity, b.UomCode ?? "", b.ProducedDate, b.QualityStatus,
        b.QualityStatusReason ?? "", b.QualityStatusChangedDate, b.QualityStatusChangedByName ?? "", b.Notes ?? "");

    [PEMS.Application.Common.PemsOperation("Production", "Summary", "Production.View")]
    public async Task<List<ProductionSummaryRow>> SummaryAsync()
    {
        var d = await orders.GetDashboardAsync();
        return [new ProductionSummaryRow(d.ActiveOrderCount, d.ReleasedOrderCount, d.ActiveRunCount, d.HeldRunCount, d.TodaysOutputQuantity, d.TodaysLossQuantity, d.UnresolvedReconciliationIssueCount)];
    }

    [PEMS.Application.Common.PemsOperation("Production", "Orders", "Production.View")]
    public async Task<List<ProductionOrderRow>> OrdersAsync(string? status = null, string? search = null) => (await orders.GetListAsync(1, 500, status, search)).Items.Select(Row).ToList();

    [PEMS.Application.Common.PemsOperation("Production", "OrderHead", "Production.View")]
    public async Task<List<ProductionOrderHeadRow>> OrderHeadAsync(int id)
    {
        var o = await orders.GetByIdAsync(id);
        return o is null ? [] : [new ProductionOrderHeadRow(o.ProductionOrderId, o.OrderNumber, o.MaterialCode + " " + o.MaterialDescription, o.PlannedQuantity, o.UomCode ?? "", o.Status, o.WorkCenterCode + " " + o.WorkCenterName, o.EquipmentTagNumber ?? "",
            o.ResponsibleEmployeeName ?? "", o.PlannedStartDate, o.PlannedFinishDate, o.ActualStartDate, o.ActualFinishDate, o.Notes ?? "", o.HoldReason ?? "", o.CancellationReason ?? "", o.CreatedBy ?? "", o.CreatedDate, o.CatalogProduct)];
    }

    [PEMS.Application.Common.PemsOperation("Production", "OrderRuns", "Production.View")]
    public async Task<List<ProductionRunRow>> OrderRunsAsync(int id) => (await orders.GetByIdAsync(id))?.Runs.Select(r => new ProductionRunRow(r.ProductionRunId, r.OrderNumber, r.RunNumber, r.Status, r.StartDate, r.EndDate, r.TotalOutputQuantity, r.TotalLossQuantity)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("Production", "RunHead", "Production.View")]
    public async Task<List<ProductionRunHeadRow>> RunHeadAsync(int id)
    {
        var r = await runs.GetByIdAsync(id);
        if (r is null) return [];
        var c = r.Reconciliation;
        return [new ProductionRunHeadRow(r.ProductionRunId, r.ProductionOrderId, r.OrderNumber, r.MaterialCode + " " + r.MaterialDescription, r.RunNumber, r.Status, r.StartDate, r.EndDate, r.WorkCenterCode ?? "", r.EquipmentTagNumber ?? "", r.OperatorEmployeeName ?? "",
            r.ShiftName ?? "", r.Notes ?? "", r.HoldReason ?? "", c.IsComparable, c.Note ?? "", c.TotalInputQuantity, c.TotalOutputQuantity, c.TotalLossQuantity, c.Difference)];
    }

    [PEMS.Application.Common.PemsOperation("Production", "BatchHead", "Production.View")]
    public async Task<List<ProductionBatchRow>> BatchHeadAsync(int id) => await runs.GetBatchByIdAsync(id) is { } b ? [Row(b)] : [];

    [PEMS.Application.Common.PemsOperation("Production", "RunVariance", "Production.View")]
    public async Task<List<ProductionRunVarianceRow>> RunVarianceAsync(int id)
    {
        var run = await runs.GetByIdAsync(id);
        if (run is null) return [];

        var order = await orders.GetByIdAsync(run.ProductionOrderId);
        var actualByCode = run.Inputs
            .GroupBy(i => i.MaterialCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (Qty: g.Sum(x => x.Quantity), Unit: g.First().UomCode ?? ""), StringComparer.OrdinalIgnoreCase);

        var allRecipes = await recipes.ListAsync();
        var matchedRecipe = allRecipes
            .Where(r => r.IsActive && (
                string.Equals(r.ProductCode, run.MaterialCode, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(r.Code, run.MaterialCode, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.VersionNumber)
            .FirstOrDefault();

        var rows = new List<ProductionRunVarianceRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (matchedRecipe is not null)
        {
            var targetQty = run.Reconciliation.TotalOutputQuantity > 0
                ? run.Reconciliation.TotalOutputQuantity
                : (order?.PlannedQuantity > 0 ? order.PlannedQuantity : matchedRecipe.BaseOutputQuantity);

            var requirements = await recipes.CalculateRequirementsAsync(matchedRecipe.ProductionRecipeId, targetQty);
            foreach (var req in requirements)
            {
                seen.Add(req.MaterialCode);
                var actual = actualByCode.TryGetValue(req.MaterialCode, out var act) ? act.Qty : 0m;
                var variance = Math.Round(actual - req.GrossPlannedQuantity, 4);
                decimal? pct = req.GrossPlannedQuantity > 0
                    ? Math.Round((variance / req.GrossPlannedQuantity) * 100m, 2)
                    : null;
                var status = variance == 0m ? "OnTarget" : (variance > 0m ? "Over" : "Under");
                rows.Add(new ProductionRunVarianceRow(req.MaterialCode, req.MaterialName, req.Unit, req.GrossPlannedQuantity, actual, variance, pct, status));
            }
        }

        foreach (var kvp in actualByCode.Where(k => !seen.Contains(k.Key)))
        {
            rows.Add(new ProductionRunVarianceRow(kvp.Key, kvp.Key, kvp.Value.Unit, 0m, kvp.Value.Qty, kvp.Value.Qty, null, "Unplanned"));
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
