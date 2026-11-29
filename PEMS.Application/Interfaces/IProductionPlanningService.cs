namespace PEMS.Application.Interfaces;

public sealed record WorkCenterLoadDto(
    int ProductionWorkCenterId,
    string WorkCenterCode,
    string WorkCenterName,
    int ScheduledOrderCount,
    decimal TotalPlannedQuantity,
    decimal ScheduledHours,
    decimal AvailableHours,
    decimal UtilizationPercent,
    string LoadStatus);

public sealed record ProductionScheduleRowDto(
    int ProductionOrderId,
    string OrderNumber,
    string MaterialCode,
    string MaterialDescription,
    string WorkCenterCode,
    string Status,
    decimal PlannedQuantity,
    string UomCode,
    DateTime? PlannedStartDate,
    DateTime? PlannedFinishDate,
    string ScheduleHealth);

public sealed record OrderMaterialShortageRowDto(
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal RequiredQuantity,
    decimal AvailableQuantity,
    decimal ShortageQuantity,
    bool IsCritical,
    string Status);

public sealed record OrderShortageSummaryDto(
    int ProductionOrderId,
    string OrderNumber,
    bool HasRecipe,
    bool HasShortage,
    int ShortageLineCount,
    string AdvisoryNote,
    List<OrderMaterialShortageRowDto> Lines);

public sealed record WorkCenterOeeRowDto(
    int ProductionWorkCenterId,
    string WorkCenterCode,
    string WorkCenterName,
    int RunCount,
    decimal PlannedRunMinutes,
    decimal DowntimeMinutes,
    decimal GoodOutputQuantity,
    decimal LossQuantity,
    decimal AvailabilityPercent,
    decimal PerformancePercent,
    decimal QualityPercent,
    decimal OeePercent,
    string OeeBand);

public interface IProductionPlanningService
{
    Task<List<WorkCenterLoadDto>> GetWorkCenterLoadAsync(DateTime fromDate, DateTime toDate, decimal hoursPerDay = 8m, CancellationToken ct = default);
    Task<List<ProductionScheduleRowDto>> GetScheduleAsync(DateTime? fromDate = null, DateTime? toDate = null, int? workCenterId = null, CancellationToken ct = default);
    Task<OrderShortageSummaryDto> CheckOrderMaterialShortageAsync(int productionOrderId, CancellationToken ct = default);
    Task<List<WorkCenterOeeRowDto>> GetOeeSummaryAsync(DateTime fromDate, DateTime toDate, int? workCenterId = null, CancellationToken ct = default);
}
