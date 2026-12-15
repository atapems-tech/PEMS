using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Reliability;

/// <summary>
/// SCRUM-1329 (W3-M): in the named-function home of the module reliability: the operations of the area Reliability, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-678: the write commands of ReliabilityController, the logic moved without change.
/// Contract: The write commands of ReliabilityController as operations (SCRUM-678): the RCM evidence and its review, the condition monitoring points and readings, the CBM strategy and the AI insights with their review. Permissions as the controller checked them on the Reliability module (Edit to generate or record, Approve to review). The page reads and the simulation stay with their pages.
/// </summary>
public sealed class ReliabilityFunctions(PEMSDbContext context, IRcmFeedbackService rcmFeedback, IConditionMonitoringService monitoring, IAIReliabilityInsightService insights, ICurrentUserService currentUser)
{
    [PEMS.Application.Common.PemsOperation("Reliability", "GenerateRcmEvidence", "Reliability.Edit")]
    public async Task<(bool Success, string? Error)> GenerateRcmEvidenceAsync()
    {
        await rcmFeedback.GenerateEvidenceAsync();
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("Reliability", "ReviewRcmRecommendation", "Reliability.Approve")]
    public Task<(bool Success, string? Error)> ReviewRcmRecommendationAsync(int recommendationId, bool accept, string? notes = null)
        => rcmFeedback.ReviewRecommendationAsync(recommendationId, accept, currentUser.UserName ?? "Unknown", notes);

    [PEMS.Application.Common.PemsOperation("Reliability", "CreateConditionMonitoringPoint", "Reliability.Edit")]
    public async Task<(bool Success, string? Error)> CreateConditionMonitoringPointAsync(int equipmentId, string variableType, string tag, string? unit = null, decimal? alarmLow = null, decimal? alarmHigh = null, string? description = null)
    {
        var (success, error, _) = await monitoring.CreatePointAsync(equipmentId, variableType, tag, unit, alarmLow, alarmHigh, description, currentUser.UserName);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("Reliability", "RecordConditionReading", "Reliability.Edit")]
    public Task<(bool Success, string? Error)> RecordConditionReadingAsync(int pointId, DateTime readingDate, decimal value, string source, string? notes = null, int? instrumentId = null)
        => monitoring.RecordReadingAsync(pointId, readingDate, value, source, notes, currentUser.UserName, instrumentId);

    // one-way, like Raise Finding: a reading marked for engineering review is never un-marked
    [PEMS.Application.Common.PemsOperation("Reliability", "MarkRequiresEngineeringReview", "Reliability.Edit")]
    public Task<(bool Success, string? Error)> MarkRequiresEngineeringReviewAsync(int readingId)
        => monitoring.MarkRequiresEngineeringReviewAsync(readingId, currentUser.UserName);

    [PEMS.Application.Common.PemsOperation("Reliability", "AssignEvaluationProfile", "Reliability.Edit")]
    public Task<(bool Success, string? Error)> AssignEvaluationProfileAsync(int pointId, int? evaluationProfileId = null)
        => monitoring.AssignEvaluationProfileAsync(pointId, evaluationProfileId);

    [PEMS.Application.Common.PemsOperation("Reliability", "CreateCbmStrategy", "Reliability.Edit")]
    public async Task<(bool Success, string? Error)> CreateCbmStrategyAsync(int equipmentId, int conditionMonitoringPointId, string? justification = null)
    {
        if (await context.MaintenanceStrategies.AnyAsync(x => x.EquipmentId == equipmentId && x.IsActive && x.ConditionMonitoringPointId == conditionMonitoringPointId))
            return (false, "یک استراتژی CBM فعال از قبل برای این نقطه‌ی پایش وجود دارد.");

        await context.MaintenanceStrategies.AddAsync(new Domain.Entities.MaintenanceStrategy
        {
            EquipmentId = equipmentId, StrategyType = "CBM", ConditionMonitoringPointId = conditionMonitoringPointId, ConsequenceCategory = "Operational",
            Justification = justification, RecommendedTriggerType = "Calendar", IsActive = true, CreatedDate = DateTime.Now
        });
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("Reliability", "GenerateAiInsights", "Reliability.Edit")]
    public async Task<(bool Success, string? Error)> GenerateAiInsightsAsync(int? equipmentClassId = null)
    {
        var result = await insights.GenerateInsightsAsync(equipmentClassId, currentUser.UserName);
        return (result.Success, result.Error);
    }

    [PEMS.Application.Common.PemsOperation("Reliability", "ReviewAiInsight", "Reliability.Approve")]
    public Task<(bool Success, string? Error)> ReviewAiInsightAsync(int insightId, bool approve, int? reviewedByEmployeeId, string? notes = null)
        => insights.ReviewInsightAsync(insightId, approve, reviewedByEmployeeId, notes);
}
