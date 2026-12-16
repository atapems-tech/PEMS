using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Reliability;

public sealed record RcmChoice(string Value, string Label);
public sealed record RcmFmeaItemRow(int FmeaItemId, string AnalysisTitle, int Revision, string AnalysisStatus, string FailureModeName, string? FailureCauseName, string? FailureEffectName, string? FailureConsequenceName,
    int? Severity, int? Occurrence, int? Detectability, int? RiskPriorityNumber, string? StrategyTypeName);
public sealed record RcmDecisionRow(int RcmDecisionId, int RcmRevision, string RcmStatus, string FailureModeName, string DecisionType, string? StrategyTypeName, string? PmTemplateName, string ConsequenceCategory, string Status);

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module reliability: the operations of the area RcmFmeaPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-744: the coverage matrix and the class detail of RcmFmeaController as read operations over the same services and tables (see <see cref="IRcmFmeaPagesOperations"/>).
/// Contract: The RCM / FMEA coverage matrix and the class detail as read operations (SCRUM-744). RcmFmeaController checked RCMFMEA.View on both pages, so every read carries it; the writes keep their own permissions (Edit, Approve) in IRcmFmeaOperations. The class pages take the equipment class id; the choice lists are of that class (a form field reads the class from the address with optionsArgs, SCRUM-820).
/// </summary>
public sealed class RcmFmeaPagesFunctions(IRcmFmeaReadinessService readiness, IFMEAService fmea, IRCMService rcm)
{
    [PEMS.Application.Common.PemsOperation("RcmFmeaPage", "Coverage", "RCMFMEA.View")]
    public async Task<RcmFmeaCoverageMatrixDto> CoverageAsync()
    {
        var matrix = await readiness.GetCoverageMatrixAsync();
        matrix.Classes = matrix.Classes.Where(c => c.EquipmentCount > 0).ToList();   // the page listed only the classes that have equipment
        return matrix;
    }

    [PEMS.Application.Common.PemsOperation("RcmFmeaPage", "Readiness", "RCMFMEA.View")]
    public Task<EquipmentClassRcmFmeaReadinessDto?> ReadinessAsync(int equipmentClassId) => readiness.GetForEquipmentClassAsync(equipmentClassId);

    [PEMS.Application.Common.PemsOperation("RcmFmeaPage", "FmeaItems", "RCMFMEA.View")]
    public async Task<List<RcmFmeaItemRow>> FmeaItemsAsync(int equipmentClassId)
        => (await fmea.GetForEquipmentClassAsync(equipmentClassId)).SelectMany(a => a.Items.Select(i => new RcmFmeaItemRow(i.FMEAItemId, a.Title, a.Revision, a.Status, i.FailureModeName, i.FailureCauseName, i.FailureEffectName,
            i.FailureConsequenceName, i.Severity, i.Occurrence, i.Detectability, i.RiskPriorityNumber, i.MaintenanceStrategyTypeName))).ToList();

    [PEMS.Application.Common.PemsOperation("RcmFmeaPage", "RcmDecisions", "RCMFMEA.View")]
    public async Task<List<RcmDecisionRow>> RcmDecisionsAsync(int equipmentClassId)
        => (await rcm.GetForEquipmentClassAsync(equipmentClassId)).SelectMany(r => r.Decisions.Select(d => new RcmDecisionRow(d.RCMDecisionId, r.Revision, r.Status, d.FailureModeName, d.DecisionType, d.MaintenanceStrategyTypeName,
            d.RecommendedPMTemplateName, d.ConsequenceCategory, d.Status))).ToList();

    [PEMS.Application.Common.PemsOperation("RcmFmeaPage", "ApprovedFmeaItemOptions", "RCMFMEA.View")]
    public async Task<List<RcmChoice>> ApprovedFmeaItemOptionsAsync(int equipmentClassId)
        => (await fmea.GetForEquipmentClassAsync(equipmentClassId)).Where(a => a.Status == "APPROVED").SelectMany(a => a.Items.Select(i => new RcmChoice(i.FMEAItemId.ToString(), $"{i.FailureModeName} ({a.Title})"))).ToList();
}
