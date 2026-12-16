using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Reliability;

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module reliability: the operations of the area RcmFmea, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-744: the write commands of RcmFmeaController, the logic moved without change (see <see cref="IRcmFmeaOperations"/>).
/// Contract: The write commands of RcmFmeaController as operations (SCRUM-744): the FMEA draft, its items and review steps, the RCM draft, decisions and review steps, and the application of an approved decision to an equipment. Permissions as the controller checked them on the RCMFMEA module (Edit to prepare, Approve to approve, reject and apply). Since SCRUM-1089 creating a functional requirement or failure runs on entity.create (rcm-functional-requirement-create, rcm-functional-failure-create).
/// </summary>
public sealed class RcmFmeaFunctions(PEMSDbContext context, IFMEAService fmea, IRCMService rcm, IRcmOperationalBridgeService bridge, ICurrentUserService currentUser)
{
    private string User => currentUser.UserName ?? "Unknown";

    [PEMS.Application.Common.PemsOperation("RcmFmea", "CreateFmeaDraft", "RCMFMEA.Edit")]
    public async Task<(bool Success, string? Error)> CreateFmeaDraftAsync(int equipmentClassId, string title, string? description = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return (false, "عنوان تحلیل FMEA الزامی است.");
        await fmea.CreateDraftAsync(equipmentClassId, title.Trim(), description, User);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("RcmFmea", "AddFmeaItem", "RCMFMEA.Edit")]
    public async Task<(bool Success, string? Error)> AddFmeaItemAsync(int fmeaAnalysisId, int failureModeId, int? functionalFailureId = null, string? detectionMethod = null, string? existingControl = null,
        string? recommendedAction = null, int? severity = null, int? occurrence = null, int? detectability = null, int? maintenanceStrategyTypeId = null, int? standardReferenceId = null)
    {
        // cause, mechanism, effect and consequence come from the failure mode itself (the first linked cause and mechanism are the default)
        var failureMode = await context.FailureModes.AsNoTracking().Include(x => x.Causes).FirstOrDefaultAsync(x => x.FailureModeId == failureModeId);
        if (failureMode == null) return (false, "Failure Mode یافت نشد.");
        var firstCauseId = failureMode.Causes.Select(x => (int?)x.FailureCauseId).FirstOrDefault();
        int? firstMechanismId = null;
        if (firstCauseId.HasValue)
            firstMechanismId = await context.FailureCauseMechanisms.Where(x => x.FailureCauseId == firstCauseId.Value).Select(x => (int?)x.FailureMechanismId).FirstOrDefaultAsync();
        try
        {
            await fmea.AddItemAsync(fmeaAnalysisId, failureModeId, functionalFailureId, firstCauseId, firstMechanismId, failureMode.FailureEffectId, failureMode.FailureConsequenceId,
                detectionMethod, existingControl, recommendedAction, severity, occurrence, detectability, maintenanceStrategyTypeId, standardReferenceId);
            return (true, null);
        }
        catch (InvalidOperationException ex) { return (false, ex.Message); }
    }

    [PEMS.Application.Common.PemsOperation("RcmFmea", "SubmitFmea", "RCMFMEA.Edit")]
    public async Task<(bool Success, string? Error)> SubmitFmeaAsync(int fmeaAnalysisId)
        => await fmea.SubmitForReviewAsync(fmeaAnalysisId, User) ? (true, null) : (false, "این تحلیل در وضعیت DRAFT نیست.");

    [PEMS.Application.Common.PemsOperation("RcmFmea", "ApproveFmea", "RCMFMEA.Approve")]
    public async Task<(bool Success, string? Error)> ApproveFmeaAsync(int fmeaAnalysisId)
        => await fmea.ApproveAsync(fmeaAnalysisId, User) ? (true, null) : (false, "این تحلیل آماده‌ی تایید نیست.");

    [PEMS.Application.Common.PemsOperation("RcmFmea", "RejectFmea", "RCMFMEA.Approve")]
    public async Task<(bool Success, string? Error)> RejectFmeaAsync(int fmeaAnalysisId)
        => await fmea.RejectAsync(fmeaAnalysisId, User) ? (true, null) : (false, "این تحلیل آماده‌ی رد نیست.");

    [PEMS.Application.Common.PemsOperation("RcmFmea", "CreateRcmDraft", "RCMFMEA.Edit")]
    public async Task<(bool Success, string? Error)> CreateRcmDraftAsync(int equipmentClassId, int fmeaAnalysisId)
    {
        await rcm.CreateDraftAsync(equipmentClassId, fmeaAnalysisId, User);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("RcmFmea", "AddRcmDecision", "RCMFMEA.Edit")]
    public async Task<(bool Success, string? Error)> AddRcmDecisionAsync(int rcmAnalysisId, int fmeaItemId, string decisionType, string consequenceCategory, int? maintenanceStrategyTypeId = null,
        int? recommendedPMTemplateId = null, string? rationale = null)
    {
        try
        {
            await rcm.AddDecisionAsync(rcmAnalysisId, fmeaItemId, decisionType, maintenanceStrategyTypeId, recommendedPMTemplateId, rationale, consequenceCategory);
            return (true, null);
        }
        catch (InvalidOperationException ex) { return (false, ex.Message); }
    }

    [PEMS.Application.Common.PemsOperation("RcmFmea", "ApproveRcmDecision", "RCMFMEA.Approve")]
    public async Task<(bool Success, string? Error)> ApproveRcmDecisionAsync(int rcmDecisionId)
        => await rcm.ApproveDecisionAsync(rcmDecisionId, User) ? (true, null) : (false, "این تصمیم آماده‌ی تایید نیست.");

    [PEMS.Application.Common.PemsOperation("RcmFmea", "SubmitRcm", "RCMFMEA.Edit")]
    public async Task<(bool Success, string? Error)> SubmitRcmAsync(int rcmAnalysisId)
        => await rcm.SubmitForReviewAsync(rcmAnalysisId, User) ? (true, null) : (false, "این تحلیل در وضعیت DRAFT نیست.");

    [PEMS.Application.Common.PemsOperation("RcmFmea", "ApproveRcm", "RCMFMEA.Approve")]
    public async Task<(bool Success, string? Error)> ApproveRcmAsync(int rcmAnalysisId)
        => await rcm.ApproveAsync(rcmAnalysisId, User) ? (true, null) : (false, "این تحلیل آماده‌ی تایید نیست.");

    [PEMS.Application.Common.PemsOperation("RcmFmea", "RejectRcm", "RCMFMEA.Approve")]
    public async Task<(bool Success, string? Error)> RejectRcmAsync(int rcmAnalysisId)
        => await rcm.RejectAsync(rcmAnalysisId, User) ? (true, null) : (false, "این تحلیل آماده‌ی رد نیست.");

    // the only way an RCM decision becomes operational; the bridge service re-checks the APPROVED status and the equipment class itself
    [PEMS.Application.Common.PemsOperation("RcmFmea", "ApplyRcmDecision", "RCMFMEA.Approve")]
    public async Task<(bool Success, string? Error)> ApplyRcmDecisionAsync(int rcmDecisionId, int equipmentId)
    {
        var result = await bridge.ApplyApprovedDecisionAsync(rcmDecisionId, equipmentId, User);
        return result.Success ? (true, null) : (false, result.Error);
    }
}
