using System.Text.Json;
using PEMS.Application.ActorResolution;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Persistence.Workflow;

/// <summary>
/// اتصال Enterprise Actor Resolver به موتور گردش‌کار. خود موتور بازیگر حل نمی‌کند؛ این Hook نتیجه‌ی Resolver را به
/// Resolved/Skipped/Failed ترجمه می‌کند و جزئیات تشخیصی را به‌صورت JSON برای Snapshot مرحله برمی‌گرداند.
/// </summary>
public class ActorResolutionWorkflowHook : IWorkflowActorResolutionHook
{
    private readonly IEnterpriseActorResolver _resolver;

    public ActorResolutionWorkflowHook(IEnterpriseActorResolver resolver) => _resolver = resolver;

    public static string ToJson(ActorResolutionResult r) => JsonSerializer.Serialize(new
    {
        r.ResponsibilityKey, r.State, r.Strategy, r.SkipReason, r.Detail,
        // Snapshot سازمانی (فقط برای ردیابی/Audit؛ درخواست باز هرگز بی‌صدا دوباره حل نمی‌شود): مسیر، سمت‌ها، کد مشکل، زمان حل
        r.OrganizationIssue, r.RequesterPositionId, r.ResolvedPositionId, ResolutionPath = r.ResolutionPath, ResolvedAt = DateTime.Now,
        Candidates = r.Candidates.Select(c => new { c.EmployeeId, c.EmployeeName, c.Reason }),
        Selected = r.SelectedEmployeeIds,
        Excluded = r.Excluded.Select(e => new { e.EmployeeId, e.EmployeeName, e.Code, e.Detail })
    });

    public async Task<WorkflowActorResolutionOutcome> ResolveAsync(WorkflowActorResolutionContext context, CancellationToken ct = default)
    {
        var res = await _resolver.ResolveAsync(
            new ActorResolutionRequest(context.Stage.ResponsibilityKey!, context.InitiatedByEmployeeId ?? 0, context.Facts), ct);
        var json = ToJson(res);

        if (res.State == ActorResolutionStates.NotApplicable)
            return new WorkflowActorResolutionOutcome(WorkflowActorResolutionKind.Skipped, res.State, Array.Empty<WorkflowActorCandidate>(), res.SkipReason, json);

        if (!res.IsUsable)
            return new WorkflowActorResolutionOutcome(WorkflowActorResolutionKind.Failed, res.State, Array.Empty<WorkflowActorCandidate>(), null, json);

        var cands = res.Candidates.Select(c => new WorkflowActorCandidate(c.EmployeeId, c.Reason, res.SelectedEmployeeIds.Contains(c.EmployeeId))).ToList();
        return new WorkflowActorResolutionOutcome(WorkflowActorResolutionKind.Resolved, res.State, cands, null, json);
    }
}
