using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Services;

/// <summary>SCRUM-744: the coverage matrix and the class detail of RcmFmeaController as read operations over the same services and tables (see <see cref="IRcmFmeaPagesOperations"/>).</summary>
public sealed class RcmFmeaPagesOperations(IRcmFmeaReadinessService readiness, IFMEAService fmea, IRCMService rcm) : IRcmFmeaPagesOperations
{
    public async Task<RcmFmeaCoverageMatrixDto> CoverageAsync()
    {
        var matrix = await readiness.GetCoverageMatrixAsync();
        matrix.Classes = matrix.Classes.Where(c => c.EquipmentCount > 0).ToList();   // the page listed only the classes that have equipment
        return matrix;
    }

    public Task<EquipmentClassRcmFmeaReadinessDto?> ReadinessAsync(int equipmentClassId) => readiness.GetForEquipmentClassAsync(equipmentClassId);

    public async Task<List<RcmFmeaItemRow>> FmeaItemsAsync(int equipmentClassId)
        => (await fmea.GetForEquipmentClassAsync(equipmentClassId)).SelectMany(a => a.Items.Select(i => new RcmFmeaItemRow(i.FMEAItemId, a.Title, a.Revision, a.Status, i.FailureModeName, i.FailureCauseName, i.FailureEffectName,
            i.FailureConsequenceName, i.Severity, i.Occurrence, i.Detectability, i.RiskPriorityNumber, i.MaintenanceStrategyTypeName))).ToList();

    public async Task<List<RcmDecisionRow>> RcmDecisionsAsync(int equipmentClassId)
        => (await rcm.GetForEquipmentClassAsync(equipmentClassId)).SelectMany(r => r.Decisions.Select(d => new RcmDecisionRow(d.RCMDecisionId, r.Revision, r.Status, d.FailureModeName, d.DecisionType, d.MaintenanceStrategyTypeName,
            d.RecommendedPMTemplateName, d.ConsequenceCategory, d.Status))).ToList();

    public async Task<List<RcmChoice>> ApprovedFmeaItemOptionsAsync(int equipmentClassId)
        => (await fmea.GetForEquipmentClassAsync(equipmentClassId)).Where(a => a.Status == "APPROVED").SelectMany(a => a.Items.Select(i => new RcmChoice(i.FMEAItemId.ToString(), $"{i.FailureModeName} ({a.Title})"))).ToList();
}
