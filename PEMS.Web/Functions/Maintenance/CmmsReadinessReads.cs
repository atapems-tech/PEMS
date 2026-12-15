using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Maintenance;

/// <summary>The totals of the operational readiness summary (one row, Id 1).</summary>
public sealed record CmmsReadinessTotalsRow(int Id, int TotalActiveEquipment, int ClassifiedEquipment, int UnclassifiedEquipment, int CriticalityReadyEquipment, int StrategyReadyEquipment,
    int PmPlanReadyEquipment, int JobPlanReadyEquipment, int SafetyReadyEquipment, int ExecutionReadyEquipment);

/// <summary>One class of the activation backlog; <c>Missing</c> lists what the class still lacks.</summary>
public sealed record CmmsClassBacklogRow(int EquipmentClassId, string Code, string Name, int EquipmentCount, int CriticalityReadyCount, int StrategyReadyCount, int PmPlanReadyCount, int ExecutionReadyCount, string Missing);

/// <summary>One equipment with its readiness state per requirement (SCRUM-674).</summary>
public sealed record CmmsEquipmentReadinessRow(int EquipmentId, string TagNumber, string EquipmentClassName, string Classification, string Criticality, string Strategy, string PmPlan, string JobPlan, string Safety, bool ExecutionReady);

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module maintenance: the operations of the area CmmsReadinessReads, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-674: the readiness summary, the class activation backlog and the equipment rows, from IEquipmentReadinessService unchanged.
/// Contract: The CMMS readiness pages as read operations over <see cref="IEquipmentReadinessService"/> (SCRUM-674); the permission is the one the controller checked.
/// </summary>
public sealed class CmmsReadinessReads(IEquipmentReadinessService readiness)
{
    [PEMS.Application.Common.PemsOperation("CmmsReadiness", "Totals", "MaintenanceMasterData.View")]
    public async Task<CmmsReadinessTotalsRow> TotalsAsync()
    {
        var s = await readiness.GetOperationalReadinessSummaryAsync();
        return new CmmsReadinessTotalsRow(1, s.TotalActiveEquipment, s.ClassifiedEquipment, s.UnclassifiedEquipment, s.CriticalityReadyEquipment, s.StrategyReadyEquipment, s.PmPlanReadyEquipment, s.JobPlanReadyEquipment, s.SafetyReadyEquipment, s.ExecutionReadyEquipment);
    }

    [PEMS.Application.Common.PemsOperation("CmmsReadiness", "ClassBacklog", "MaintenanceMasterData.View")]
    public async Task<List<CmmsClassBacklogRow>> ClassBacklogAsync()
        => (await readiness.GetClassActivationBacklogAsync()).Select(c => new CmmsClassBacklogRow(c.EquipmentClassId, c.Code, c.Name, c.EquipmentCount, c.CriticalityReadyCount, c.StrategyReadyCount, c.PmPlanReadyCount, c.ExecutionReadyCount, string.Join("; ", c.MissingRequirements))).ToList();

    [PEMS.Application.Common.PemsOperation("CmmsReadiness", "Equipment", "MaintenanceMasterData.View")]
    public async Task<List<CmmsEquipmentReadinessRow>> EquipmentAsync()
    {
        var all = new List<CmmsEquipmentReadinessRow>();
        for (var page = 1; page <= 100; page++)
        {
            var result = await readiness.GetEquipmentReadinessAsync(null, page, 100);
            all.AddRange(result.Items.Select(r => new CmmsEquipmentReadinessRow(r.EquipmentId, r.TagNumber, r.EquipmentClassName ?? "", r.Classification, r.Criticality, r.Strategy, r.PmPlan, r.JobPlan, r.Safety, r.ExecutionReady)));
            if (result.Items.Count == 0 || all.Count >= result.TotalCount) break;
        }
        return all;
    }
}
