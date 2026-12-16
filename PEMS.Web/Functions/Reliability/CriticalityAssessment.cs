using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Reliability;

public sealed record CriticalityAssessmentQueueRow(int Id, string EquipmentTag, string EquipmentClass, string FrameworkVersion, string Status, string ProposedClass, string PreparedBy, string ApprovedBy, DateTime CreatedDate);

public sealed record CriticalityAssessmentHeadRow(int Id, string EquipmentTag, string EquipmentClass, string FrameworkVersion, string Status, DateTime? AssessmentDate, string PreparedBy, string ReviewedBy, string ApprovedBy,
    DateTime? ApprovedAt, string ReasonForChange, string SafetyScore, string ProductionScore, string EnvironmentScore, string CalculatedMaxScore, string ProposedClass, string Rationale, int EvidenceCount, int PriorCount);

public sealed record CriticalityAssessmentDashboardRow(int TotalActiveEquipment, int Assessed, int Unassessed, int Approved, int UnderReview, int Draft, int Superseded, int PublishedA, int PublishedB, int PublishedC, int PublishedOther, string FrameworkVersion);

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module reliability: the operations of the area CriticalityAssessment, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-678, 701: the engineering criticality assessment over ICriticalityAssessmentService (same service, same actor).
/// Contract: The engineering criticality assessment as operations (SCRUM-678, 701): the queue, one assessment, its evidence and history, the dashboard counts (View), the draft creation (Create), the scores, evidence and submit (Edit), the approve and the reject back to draft (Approve). The permissions are the ones the controller checked on the CriticalityAssessment module; the current user is the actor.
/// </summary>
public sealed class CriticalityAssessmentFunctions(ICriticalityAssessmentService service, ICurrentUserService currentUser)
{
    private const int RowLimit = 5000;

    private static CriticalityAssessmentQueueRow Row(CriticalityAssessmentListDto a)
        => new(a.CriticalityAssessmentId, a.EquipmentTagNumber, a.EquipmentClassName ?? "", a.FrameworkVersion, a.Status, a.ProposedCriticalityClass ?? "", a.PreparedBy ?? "", a.ApprovedBy ?? "", a.CreatedDate);

    private static string Score(int? value) => value?.ToString() ?? "";

    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "Queue", "CriticalityAssessment.View")]
    public async Task<List<CriticalityAssessmentQueueRow>> QueueAsync(string? status = null)
        => (await service.GetQueueAsync(string.IsNullOrWhiteSpace(status) ? null : status, null, 1, RowLimit)).Items.Select(Row).ToList();

    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "Head", "CriticalityAssessment.View")]
    public async Task<List<CriticalityAssessmentHeadRow>> HeadAsync(int id)
        => await service.GetByIdAsync(id) is { } a
            ? [new(a.CriticalityAssessmentId, a.EquipmentTagNumber, a.EquipmentClassName ?? "", a.FrameworkVersion, a.Status, a.AssessmentDate, a.PreparedBy ?? "", a.ReviewedBy ?? "", a.ApprovedBy ?? "", a.ApprovedAt,
                a.ReasonForChange ?? "", Score(a.SafetyScore), Score(a.ProductionScore), Score(a.EnvironmentScore), Score(a.CalculatedMaxScore), a.ProposedCriticalityClass ?? "", a.Rationale ?? "", a.Evidence.Count, a.PriorAssessments.Count)]
            : [];

    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "History", "CriticalityAssessment.View")]
    public async Task<List<CriticalityAssessmentQueueRow>> HistoryAsync(int id)
        => (await service.GetByIdAsync(id))?.PriorAssessments.Select(Row).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "Dashboard", "CriticalityAssessment.View")]
    public async Task<List<CriticalityAssessmentDashboardRow>> DashboardAsync()
    {
        var d = await service.GetDashboardAsync();
        return [new(d.TotalActiveEquipment, d.Assessed, d.Unassessed, d.Approved, d.UnderReview, d.Draft, d.Superseded, d.PublishedCriticalityA, d.PublishedCriticalityB, d.PublishedCriticalityC, d.PublishedCriticalityOther, d.FrameworkVersion)];
    }

    /// <summary>The id of the new draft (the action opens it); a refusal of the service is shown as it is.</summary>
    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "CreateDraft", "CriticalityAssessment.Create")]
    public async Task<int> CreateDraftAsync(int equipmentId, string? rationale = null)
    {
        var (success, error, id) = await service.CreateDraftAsync(equipmentId, currentUser.UserName, rationale);
        if (!success) throw new InvalidOperationException(error ?? "The assessment could not be created.");
        return id ?? 0;
    }

    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "SetScores", "CriticalityAssessment.Edit")]
    public Task<(bool Success, string? Error)> SetScoresAsync(int id, int? safetyScore = null, int? productionScore = null, int? environmentScore = null, string? rationale = null)
        => service.SetDimensionScoresAsync(id, safetyScore, productionScore, environmentScore, rationale);

    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "AddEvidence", "CriticalityAssessment.Edit")]
    public Task<(bool Success, string? Error)> AddEvidenceAsync(int id, string sourceType, string description, string? sourceIdentifier = null, string? reference = null)
        => service.AddEvidenceAsync(id, sourceType, sourceIdentifier, reference, description, currentUser.UserName);

    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "SubmitForReview", "CriticalityAssessment.Edit")]
    public Task<(bool Success, string? Error)> SubmitForReviewAsync(int id) => service.SubmitForReviewAsync(id, currentUser.UserName);
    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "Approve", "CriticalityAssessment.Approve")]
    public Task<(bool Success, string? Error)> ApproveAsync(int id) => service.ApproveAsync(id, currentUser.UserName);
    [PEMS.Application.Common.PemsOperation("CriticalityAssessment", "Reject", "CriticalityAssessment.Approve")]
    public Task<(bool Success, string? Error)> RejectAsync(int id) => service.RejectAsync(id, currentUser.UserName);
}
