using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Reliability;

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module reliability: the operations of the area ReliabilityPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-746: the reads of the reliability pages over the same services the controller called.
/// Contract: The reads of the reliability pages as operations (SCRUM-746): each one answers what the service already answers (the DTOs of the analytics, intelligence, RAM, condition monitoring, predictive and AI services), the operation data source turns an answer into rows and a nested list is reached with its <c>path</c>. The permission is the one ReliabilityController checked on every read: Reliability.View. The commands are in IReliabilityOperations; the page that was a POST (the Monte Carlo simulation) is a read with its parameters.
/// </summary>
public sealed class ReliabilityPagesFunctions(IReliabilityService reliability, IReliabilityAnalyticsService analytics, IReliabilityDataQualityService dataQuality, IReliabilityIntelligenceService intelligence,
    IRcmFeedbackService rcmFeedback, IRamWeibullService ramWeibull, IReliabilitySimulationService simulation, IConditionMonitoringService monitoring, IPredictiveMaintenanceService predictive,
    IAIReliabilityInsightService aiInsights, IClassIntelligenceService classIntelligence, IEquipmentIntelligenceService equipmentIntelligence)
{
    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Fleet", "Reliability.View")]
    public Task<List<EquipmentReliabilityDto>> FleetAsync() => reliability.GetFleetReliabilityAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "ClassReliability", "Reliability.View")]
    public Task<List<EquipmentClassReliabilityDto>> ClassReliabilityAsync() => analytics.GetClassReliabilityAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "ClassReliabilityOne", "Reliability.View")]
    public Task<EquipmentClassReliabilityDto?> ClassReliabilityOneAsync(int id) => analytics.GetClassReliabilityAsync(id);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "FailureModePareto", "Reliability.View")]
    public Task<List<FailureParetoItemDto>> FailureModeParetoAsync(DateTime? from = null, DateTime? to = null, int top = 20) => analytics.GetFailureModeParetoAsync(from, to, top);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "FailureCausePareto", "Reliability.View")]
    public Task<List<FailureParetoItemDto>> FailureCauseParetoAsync(DateTime? from = null, DateTime? to = null, int top = 20) => analytics.GetFailureCauseParetoAsync(from, to, top);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "BadActors", "Reliability.View")]
    public Task<List<BadActorDto>> BadActorsAsync(DateTime? from = null, DateTime? to = null, int top = 20) => analytics.GetBadActorsAsync(from, to, top);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "MonthlyTrend", "Reliability.View")]
    public Task<List<ReliabilityTrendPointDto>> MonthlyTrendAsync(DateTime? from = null, DateTime? to = null) => analytics.GetMonthlyTrendAsync(from, to);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Equipment", "Reliability.View")]
    public Task<EquipmentReliabilityDto?> EquipmentAsync(int id) => reliability.GetEquipmentReliabilityAsync(id);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "FailureHistory", "Reliability.View")]
    public async Task<List<FailureHistoryItemDto>> FailureHistoryAsync(int id) => (await reliability.GetEquipmentReliabilityAsync(id))?.FailureHistory ?? [];

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "DataQuality", "Reliability.View")]
    public Task<ReliabilityDataQualityDto> DataQualityAsync() => dataQuality.GetDataQualityAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "PmCompliance", "Reliability.View")]
    public Task<PmComplianceDto> PmComplianceAsync(DateTime? from = null, DateTime? to = null, int? equipmentClassId = null) => intelligence.GetPmComplianceAsync(from, to, equipmentClassId);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "MaintenanceTypes", "Reliability.View")]
    public async Task<List<MaintenanceTypeItemDto>> MaintenanceTypesAsync(DateTime? from = null, DateTime? to = null) => (await intelligence.GetMaintenanceTypeBreakdownAsync(from, to)).Items;

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "EmergencyWork", "Reliability.View")]
    public Task<MaintenanceTypeBreakdownDto> EmergencyWorkAsync(DateTime? from = null, DateTime? to = null) => intelligence.GetMaintenanceTypeBreakdownAsync(from, to);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "RepeatFailures", "Reliability.View")]
    public Task<List<RepeatFailureGroupDto>> RepeatFailuresAsync(DateTime? from = null, DateTime? to = null) => intelligence.GetRepeatFailuresAsync(from, to);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Effectiveness", "Reliability.View")]
    public Task<MaintenanceEffectivenessDto> EffectivenessAsync() => intelligence.GetMaintenanceEffectivenessAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "CriticalityMatrix", "Reliability.View")]
    public Task<List<CriticalityMatrixRowDto>> CriticalityMatrixAsync() => intelligence.GetCriticalityFailureMatrixAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "CriticalityMaintenanceMatrix", "Reliability.View")]
    public Task<List<CriticalityFailureMaintenanceRowDto>> CriticalityMaintenanceMatrixAsync() => intelligence.GetCriticalityFailureMaintenanceMatrixAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Recommendations", "Reliability.View")]
    public Task<List<RcmReviewRecommendationDto>> RecommendationsAsync(string? status = null) => rcmFeedback.GetRecommendationsAsync(string.IsNullOrWhiteSpace(status) ? null : status);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Ram", "Reliability.View")]
    public Task<RamAnalysisDto> RamAsync(int id) => ramWeibull.GetRamAnalysisAsync(id);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Weibull", "Reliability.View")]
    public Task<WeibullAnalysisDto> WeibullAsync(int id) => ramWeibull.GetWeibullAnalysisAsync(id);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Simulation", "Reliability.View")]
    public Task<ReliabilitySimulationDto> SimulationAsync(int id, int iterations = 1000, double horizonHours = 8760) => simulation.SimulateAvailabilityAsync(id, iterations, horizonHours);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "EquipmentIntelligence", "Reliability.View")]
    public Task<EquipmentIntelligenceProfileDto?> EquipmentIntelligenceAsync(int id) => equipmentIntelligence.GetProfileAsync(id);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "ClassIntelligence", "Reliability.View")]
    public Task<ClassIntelligenceProfileDto?> ClassIntelligenceAsync(int id) => classIntelligence.GetClassIntelligenceAsync(id);

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "CbmDashboard", "Reliability.View")]
    public Task<CbmDashboardDto> CbmDashboardAsync() => monitoring.GetCbmDashboardAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "ConditionFoundation", "Reliability.View")]
    public Task<ConditionMonitoringFoundationStatusDto> ConditionFoundationAsync() => monitoring.GetFoundationStatusAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "ConditionPoints", "Reliability.View")]
    public Task<List<ConditionMonitoringPointDto>> ConditionPointsAsync(int equipmentId) => monitoring.GetPointsForEquipmentAsync(equipmentId);

    // the range of the trend is always bounded: a preset (7, 30, 90, 365 days) or a custom range of at most two years, never the whole history
    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "Trend", "Reliability.View")]
    public Task<ConditionMonitoringTrendDto?> TrendAsync(int pointId, string range = "30", DateTime? from = null, DateTime? to = null)
    {
        DateTime fromDate, toDate;
        if (range == "custom" && from.HasValue && to.HasValue)
        {
            fromDate = from.Value.Date;
            toDate = to.Value.Date.AddDays(1).AddTicks(-1);
            if ((toDate - fromDate).TotalDays > 730) fromDate = toDate.AddDays(-730);
        }
        else
        {
            var days = range switch { "7" => 7, "90" => 90, "365" => 365, _ => 30 };
            toDate = DateTime.Now;
            fromDate = toDate.AddDays(-days);
        }
        return monitoring.GetTrendAsync(pointId, fromDate, toDate);
    }

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "PredictiveReadiness", "Reliability.View")]
    public Task<PredictiveMaintenanceReadinessDto> PredictiveReadinessAsync() => predictive.GetReadinessAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "PredictiveModels", "Reliability.View")]
    public Task<List<PredictiveMaintenanceModelDto>> PredictiveModelsAsync() => predictive.GetModelsAsync();

    [PEMS.Application.Common.PemsOperation("ReliabilityPage", "AiInsights", "Reliability.View")]
    public Task<List<AIReliabilityInsightDto>> AiInsightsAsync(string? status = null) => aiInsights.GetInsightsAsync(string.IsNullOrWhiteSpace(status) ? null : status);
}
