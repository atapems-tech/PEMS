using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Reliability;

public sealed record ClassificationSummaryRow(int TotalActiveEquipment, int ClassifiedCount, int UnclassifiedCount, double CoveragePercent, int PendingReviewCount);
public sealed record ClassificationBreakdownRow(string Group, string Key, int Count);
public sealed record ClassificationSuggestionRow(int Id, string TagNumber, string EquipmentName, string EquipmentType, string Discipline, string SuggestedClass, string Confidence, string Source, string Reason, string Status,
    string ReviewedBy, DateTime? ReviewedAt, DateTime CreatedDate);
public sealed record ClassCoverageRow(int Id, string Code, string Name, string ParentClass, int EquipmentCount, int Activities, int PmTemplates, int JobPlans, int FailureModes, int StandardReferences, int StrategyTypes, string Gaps);
public sealed record CoverageSummaryRow(int ClassesWithEquipment, int ClassesWithActivities, int ClassesWithPmTemplates, int ClassesWithFailureModes, int ClassesWithStandards, int ClassesWithJobPlans,
    double ActivityCoveragePercent, double PmTemplateCoveragePercent, double FailureModeCoveragePercent, double StandardsCoveragePercent);
public sealed record CriticalityRow(int Id, string EquipmentTag, string CriticalityClass, string RiskLevel, string SafetyImpact, string ProductionImpact, string EnvironmentImpact);
public sealed record CriticalityCountsRow(int Id, int ClassA, int ClassB, int ClassC, int Unassessed);

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module reliability: the operations of the area RegisterPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-691, 693: the read pages of the equipment classification and the equipment criticality list, the logic of the controllers moved without change (see <see cref="IRegisterPagesOperations"/>).
/// Contract: The read pages of the equipment classification (dashboard, review queue, coverage) and the equipment criticality list as operations (SCRUM-691, 693): the permissions are the ones the controllers checked (MaintenanceMasterData.View and EquipmentCriticality.View). The accept and reject of a suggestion and the criticality assessment are commands of the register operations.
/// </summary>
public sealed class RegisterPagesFunctions(PEMSDbContext context, IEquipmentClassificationService classification, IEquipmentClassCoverageService coverage)
{
    private const int RowLimit = 5000;

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "Summary", "MaintenanceMasterData.View")]
    public async Task<List<ClassificationSummaryRow>> ClassificationSummaryAsync()
    {
        var d = await classification.GetDashboardAsync();
        return [new(d.TotalActiveEquipment, d.ClassifiedCount, d.UnclassifiedCount, d.CoveragePercent, d.PendingReviewCount)];
    }

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "Breakdown", "MaintenanceMasterData.View")]
    public async Task<List<ClassificationBreakdownRow>> ClassificationBreakdownAsync()
    {
        var d = await classification.GetDashboardAsync();
        var rows = new List<ClassificationBreakdownRow>();
        void Add(string group, IEnumerable<CountByKeyDto> items) => rows.AddRange(items.Select(i => new ClassificationBreakdownRow(group, i.Key, i.Count)));
        Add("By confidence", d.ByConfidence);
        Add("By source", d.BySource);
        Add("By equipment class", d.ByEquipmentClass);
        Add("Pending suggestions by confidence", d.PendingSuggestionsByConfidence);
        Add("Unclassified by discipline", d.UnclassifiedByDiscipline);
        Add("Top unclassified equipment types", d.TopUnclassifiedEquipmentTypes);
        Add("Top unclassified equipment names", d.TopUnclassifiedEquipmentNames);
        Add("Top unclassified tag patterns", d.TopUnclassifiedTagPatterns);
        return rows;
    }

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "ReviewQueue", "MaintenanceMasterData.View")]
    public async Task<List<ClassificationSuggestionRow>> ReviewQueueAsync(string? status = null)
        => (await classification.GetReviewQueueAsync(1, RowLimit, string.IsNullOrWhiteSpace(status) ? "PENDING" : status)).Items
            .Select(i => new ClassificationSuggestionRow(i.SuggestionId, i.TagNumber, i.EquipmentName, i.EquipmentType, i.DisciplineName ?? "", i.SuggestedEquipmentClassName, i.Confidence, i.Source, i.Reason, i.Status,
                i.ReviewedBy ?? "", i.ReviewedAt, i.CreatedDate)).ToList();

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "CoverageSummary", "MaintenanceMasterData.View")]
    public async Task<List<CoverageSummaryRow>> CoverageSummaryAsync()
    {
        var m = await coverage.GetCoverageMatrixAsync();
        return [new(m.ClassesWithEquipment, m.ClassesWithDirectOrInheritedActivities, m.ClassesWithDirectOrInheritedPMTemplates, m.ClassesWithDirectOrInheritedFailureModes, m.ClassesWithDirectOrInheritedStandards,
            m.ClassesWithJobPlans, m.ActivityCoveragePercent, m.PMTemplateCoveragePercent, m.FailureModeCoveragePercent, m.StandardsCoveragePercent)];
    }

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "CoverageClasses", "MaintenanceMasterData.View")]
    public async Task<List<ClassCoverageRow>> CoverageClassesAsync()
        => (await coverage.GetCoverageMatrixAsync()).Classes
            .Select(c => new ClassCoverageRow(c.EquipmentClassId, c.Code, c.Name, c.ParentClassName ?? "", c.EquipmentCount, c.TotalActivityCoverage, c.DirectPMTemplateCount + c.InheritedPMTemplateCount,
                c.DirectJobPlanCount + c.InheritedJobPlanCount, c.TotalFailureModeCoverage, c.DirectStandardReferenceCount + c.InheritedStandardReferenceCount, c.StrategyTypeCount, string.Join(" | ", c.GapReasons))).ToList();

    [PEMS.Application.Common.PemsOperation("EquipmentCriticality", "List", "EquipmentCriticality.View")]
    public async Task<List<CriticalityRow>> CriticalityListAsync(string? criticalityClass = null)
    {
        var query = context.EquipmentCriticalities.AsNoTracking().Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(criticalityClass)) query = query.Where(x => x.CriticalityClass == criticalityClass);
        return (await query.OrderBy(x => x.CriticalityClass).ThenBy(x => x.Equipment!.TagNumber).ThenBy(x => x.EquipmentCriticalityId).Take(RowLimit)
            .Select(x => new { x.EquipmentCriticalityId, Tag = x.Equipment!.TagNumber, x.CriticalityClass, x.RiskLevel, x.SafetyImpact, x.ProductionImpact, x.EnvironmentImpact }).ToListAsync())
            .Select(x => new CriticalityRow(x.EquipmentCriticalityId, x.Tag ?? "", x.CriticalityClass, x.RiskLevel ?? "", x.SafetyImpact ?? "", x.ProductionImpact ?? "", x.EnvironmentImpact ?? "")).ToList();
    }

    [PEMS.Application.Common.PemsOperation("EquipmentCriticality", "Counts", "EquipmentCriticality.View")]
    public async Task<List<CriticalityCountsRow>> CriticalityCountsAsync()
    {
        var counts = await context.EquipmentCriticalities.AsNoTracking().Where(x => x.IsActive).GroupBy(x => x.CriticalityClass).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        // equipment with no analysis yet: EXISTS in SQL, never a full load
        var unassessed = await context.Equipments.CountAsync(x => x.IsActive && !context.EquipmentCriticalities.Any(c => c.EquipmentId == x.EquipmentId && c.IsActive));
        return [new(1, counts.GetValueOrDefault("A"), counts.GetValueOrDefault("B"), counts.GetValueOrDefault("C"), unassessed)];
    }
}
