namespace PEMS.Application.Interfaces;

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

/// <summary>
/// The production screens (SCRUM-737, 738, 739) as read operations: the dashboard (counts, active orders, recent batches and losses), the order list and details with its runs, the run details (inputs, outputs, losses, events,
/// reconciliation) and the batch details, with the choices of the forms. The commands are the service operations (ProductionOrder and ProductionRun models). Every read needs Production.View.
/// </summary>
public interface IProductionOperations
{
    [PEMS.Application.Common.PemsOperation("Production", "Summary", "Production.View")]
    Task<List<ProductionSummaryRow>> SummaryAsync();

    [PEMS.Application.Common.PemsOperation("Production", "Orders", "Production.View")]
    Task<List<ProductionOrderRow>> OrdersAsync(string? status = null, string? search = null);

    [PEMS.Application.Common.PemsOperation("Production", "OrderHead", "Production.View")]
    Task<List<ProductionOrderHeadRow>> OrderHeadAsync(int id);

    [PEMS.Application.Common.PemsOperation("Production", "OrderRuns", "Production.View")]
    Task<List<ProductionRunRow>> OrderRunsAsync(int id);

    [PEMS.Application.Common.PemsOperation("Production", "RunHead", "Production.View")]
    Task<List<ProductionRunHeadRow>> RunHeadAsync(int id);

    [PEMS.Application.Common.PemsOperation("Production", "BatchHead", "Production.View")]
    Task<List<ProductionBatchRow>> BatchHeadAsync(int id);

    [PEMS.Application.Common.PemsOperation("Production", "RunVariance", "Production.View")]
    Task<List<ProductionRunVarianceRow>> RunVarianceAsync(int id);

    [PEMS.Application.Common.PemsOperation("Production", "Schedule", "Production.View")]
    Task<List<ProductionScheduleRowDto>> ScheduleAsync(DateTime? from = null, DateTime? to = null, int? workCenterId = null);

    [PEMS.Application.Common.PemsOperation("Production", "WorkCenterLoad", "Production.View")]
    Task<List<WorkCenterLoadDto>> WorkCenterLoadAsync(DateTime? from = null, DateTime? to = null);

    [PEMS.Application.Common.PemsOperation("Production", "OrderShortageCheck", "Production.View")]
    Task<List<OrderMaterialShortageRowDto>> OrderShortageCheckAsync(int id);

    [PEMS.Application.Common.PemsOperation("Production", "Oee", "Production.View")]
    Task<List<WorkCenterOeeRowDto>> OeeAsync(DateTime? from = null, DateTime? to = null, int? workCenterId = null);

    /// <summary>Robust DEC B2 (SCRUM-1072): recipe create runs on entity.create; the one rule the entity layer cannot say stays here as its validation operation (SCRUM-774): a catalog product, when given, is active.</summary>
    [PEMS.Application.Common.PemsOperation("ProductionRecipe", "ValidateCreate", "Production.Create")]
    Task<(bool Success, string? Error)> ValidateRecipeCreateAsync(int? productionProductId = null);
}
