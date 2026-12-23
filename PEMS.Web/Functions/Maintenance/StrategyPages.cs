using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using System.Text;

namespace PEMS.Web.Functions.Maintenance;

public sealed record StrategyCoverageSummaryRow(int Id, int TotalEquipment, int CoveredEquipment, double CoveredPercent, int UnratedEquipment, int UnclassifiedEquipment, int CriticalWithoutStrategyTotal, bool NoCriticalityData);
public sealed record StrategyCoverageGroupRow(string Key, int TotalEquipment, int WithApprovedStrategy, int WithoutStrategy, double CoveragePercent);
public sealed record StrategyUncoveredRow(int EquipmentId, string Tag, string Name, string? EquipmentClassName, string? Area, string? Unit, string? CriticalityClass);
public sealed record StrategyTagIdentityRow(int EquipmentId, string Tag, string Name, string? EquipmentClassName, string? AreaUnit, string? CriticalityClass);
public sealed record StrategyTagAssignmentRow(int AssignmentId, int MaintenanceStrategyId, int StrategyVersion, string OverrideStatus, int PlanCount);
public sealed record StrategyTagPlanRow(int MaintenancePlanId, string PlanNumber, string Title, int? StrategyVersion, DateTime? NextDueDate);
public sealed record StrategyTagWorkOrderRow(int WorkOrderId, string WorkOrderNumber, string Status, string Priority);
public sealed record StrategyFileAnswer(byte[] Bytes, string FileName, string ContentType);

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): in the named-function home of the module maintenance: the coverage report and the tag view (same operations, permissions and texts). The list and the details are sources over the model maintenance.strategy.
/// Was: SCRUM-829: the coverage report, the tag view and the failure-mode picker of MaintenanceStrategyController as read operations over the same services (see <see cref="IStrategyPagesOperations"/>).
/// Contract: SCRUM-829: the read screens of MaintenanceStrategyController that are not the list, details or forms: the coverage report (figures, two breakdowns, the uncovered critical equipment and its CSV), the maintenance view of one tag and the failure-mode picker. MaintenanceStrategy.View is the right the controller checked on each of them.
/// </summary>
public sealed class StrategyPagesFunctions(IStrategyCoverageService coverage, IStrategyAssignmentService assignments, IMemoryCache? cache = null)
{

    private Task<StrategyCoverageDto> GetCoverageCachedAsync()
        => cache is null
            ? coverage.GetCoverageAsync()
            : cache.GetOrCreateAsync("strategy:coverage:default", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10);
                return coverage.GetCoverageAsync();
            })!;

    private Task<TagMaintenanceViewDto?> GetTagViewCachedAsync(int equipmentId)
        => cache is null
            ? assignments.GetTagViewAsync(equipmentId)
            : cache.GetOrCreateAsync($"strategy:tag-view:{equipmentId}", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5);
                return assignments.GetTagViewAsync(equipmentId);
            });

    [PemsOperation("StrategyPage", "CoverageSummary", "MaintenanceStrategy.View")]
    public async Task<List<StrategyCoverageSummaryRow>> CoverageSummaryAsync()
    {
        var c = await GetCoverageCachedAsync();
        var pct = c.TotalEquipment == 0 ? 0 : Math.Round(100.0 * c.CoveredEquipment / c.TotalEquipment, 1);
        return [new StrategyCoverageSummaryRow(1, c.TotalEquipment, c.CoveredEquipment, pct, c.UnratedEquipment, c.UnclassifiedEquipment, c.CriticalWithoutStrategyTotal, c.UnratedEquipment == c.TotalEquipment && c.TotalEquipment > 0)];
    }

    private static List<StrategyCoverageGroupRow> Groups(IEnumerable<CoverageRowDto> rows)
        => rows.Select(r => new StrategyCoverageGroupRow(r.Key, r.TotalEquipment, r.WithApprovedStrategy, r.WithoutStrategy, r.CoveragePercent)).ToList();

    [PemsOperation("StrategyPage", "CoverageByCriticality", "MaintenanceStrategy.View")]
    public async Task<List<StrategyCoverageGroupRow>> CoverageByCriticalityAsync() => Groups((await GetCoverageCachedAsync()).ByCriticality);

    [PemsOperation("StrategyPage", "CoverageByClass", "MaintenanceStrategy.View")]
    public async Task<List<StrategyCoverageGroupRow>> CoverageByClassAsync() => Groups((await GetCoverageCachedAsync()).ByClass);

    [PemsOperation("StrategyPage", "UncoveredCritical", "MaintenanceStrategy.View")]
    public async Task<List<StrategyUncoveredRow>> UncoveredCriticalAsync()
        => (await GetCoverageCachedAsync()).CriticalWithoutStrategy
            .Select(r => new StrategyUncoveredRow(r.Equipment.EquipmentId, r.Equipment.Tag, r.Equipment.Name, r.Equipment.EquipmentClassName, r.Equipment.Area, r.Equipment.Unit, r.Equipment.CriticalityClass)).ToList();

    [PemsOperation("StrategyPage", "UncoveredCsv", "MaintenanceStrategy.View")]
    public async Task<StrategyFileAnswer> UncoveredCsvAsync()
    {
        var all = await coverage.GetCoverageAsync(topUncoveredCritical: 5000);
        var sb = new StringBuilder("Tag,Name,Class,Area,Unit,Criticality\n");
        foreach (var r in all.CriticalWithoutStrategy)
        {
            var e = r.Equipment;
            sb.Append(string.Join(',', new[] { e.Tag, e.Name, e.EquipmentClassName, e.Area, e.Unit, e.CriticalityClass }.Select(v => "\"" + (v ?? "").Replace("\"", "\"\"") + "\""))).Append('\n');
        }
        return new StrategyFileAnswer(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "critical-equipment-without-strategy.csv", "text/csv");
    }

    [PemsOperation("StrategyPage", "TagIdentity", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagIdentityRow>> TagIdentityAsync(int equipmentId)
    {
        var v = await GetTagViewCachedAsync(equipmentId);
        if (v == null) return [];
        var e = v.Equipment;
        var areaUnit = string.Join(" / ", new[] { e.Area, e.Unit }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return [new StrategyTagIdentityRow(e.EquipmentId, e.Tag, e.Name, e.EquipmentClassName, areaUnit.Length > 0 ? areaUnit : null, e.CriticalityClass)];
    }

    [PemsOperation("StrategyPage", "TagAssignments", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagAssignmentRow>> TagAssignmentsAsync(int equipmentId)
        => (await GetTagViewCachedAsync(equipmentId))?.Assignments.Select(a => new StrategyTagAssignmentRow(a.AssignmentId, a.MaintenanceStrategyId, a.StrategyVersion, a.OverrideStatus, a.PlanCount)).ToList() ?? [];

    [PemsOperation("StrategyPage", "TagPlans", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagPlanRow>> TagPlansAsync(int equipmentId)
        => (await GetTagViewCachedAsync(equipmentId))?.Plans.Select(p => new StrategyTagPlanRow(p.MaintenancePlanId, p.PlanNumber, p.Title, p.StrategyVersion, p.NextDueDate)).ToList() ?? [];

    [PemsOperation("StrategyPage", "TagWorkOrders", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagWorkOrderRow>> TagWorkOrdersAsync(int equipmentId)
        => (await GetTagViewCachedAsync(equipmentId))?.OpenWorkOrders.Select(w => new StrategyTagWorkOrderRow(w.WorkOrderId, w.WorkOrderNumber, w.Status, w.Priority)).ToList() ?? [];
}
