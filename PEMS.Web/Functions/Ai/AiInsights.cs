using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Ai;

/// <summary>
/// SCRUM-1340 (W5-D): in the named-function home of the module ai: the operations of the area AiInsights, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-668: the engineering copilot reads in the shapes of the operations below; the numbers still come from <see cref="IEngineeringCopilotService"/>.
/// Contract: The reads of the engineering copilot page as operations, in the shapes a grid or a record binding can show (SCRUM-668).
/// </summary>
public sealed class AiInsightsFunctions(IEngineeringCopilotService copilot)
{
    [PEMS.Application.Common.PemsOperation("AiInsights", "NcrPatterns")]
    public async Task<List<AiNcrPatternRow>> NcrPatternsAsync(int? projectId = null)
        => (await copilot.GetRecurringNcrPatternsAsync(projectId)).Select(p => new AiNcrPatternRow(p.EquipmentId, p.EquipmentTagNumber, p.EquipmentName, p.NcrCount, string.Join(", ", p.NcrNumbers), p.DominantQCDiscipline, p.HasOpenMOC, p.Suggestion)).ToList();

    [PEMS.Application.Common.PemsOperation("AiInsights", "DelaySummary")]
    public async Task<AiDelaySummaryRow> DelaySummaryAsync(int? projectId = null)
    {
        var delay = await copilot.GetDelayRootCauseAnalysisAsync(projectId);
        return new AiDelaySummaryRow(delay.TotalDelayedDocuments, delay.AverageDelayDays, delay.NarrativeSummary);
    }

    [PEMS.Application.Common.PemsOperation("AiInsights", "DelayByDiscipline")]
    public async Task<List<AiDelayGroupRow>> DelayByDisciplineAsync(int? projectId = null)
        => (await copilot.GetDelayRootCauseAnalysisAsync(projectId)).ByDiscipline.Select(g => new AiDelayGroupRow(g.GroupName, g.Count, g.AvgDelayDays)).ToList();

    [PEMS.Application.Common.PemsOperation("AiInsights", "DelayByStage")]
    public async Task<List<AiDelayGroupRow>> DelayByStageAsync(int? projectId = null)
        => (await copilot.GetDelayRootCauseAnalysisAsync(projectId)).ByStage.Select(g => new AiDelayGroupRow(g.GroupName, g.Count, g.AvgDelayDays)).ToList();

    [PEMS.Application.Common.PemsOperation("AiInsights", "DelayByVendor")]
    public async Task<List<AiDelayGroupRow>> DelayByVendorAsync(int? projectId = null)
        => (await copilot.GetDelayRootCauseAnalysisAsync(projectId)).ByVendor.Select(g => new AiDelayGroupRow(g.GroupName, g.Count, g.AvgDelayDays)).ToList();
}
