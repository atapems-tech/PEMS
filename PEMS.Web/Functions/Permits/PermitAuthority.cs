using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Permits;

/// <summary>
/// SCRUM-1329 (W3-M): the one code path of the permit authority (pitfall 7). The commands that refuse an action (respond to the approval, close, start work, emergency override,
/// verify an isolation, confirm, resolve or accept a SIMOPS conflict) and the details page that explains a refusal before the click (the notices of its head) ask the same
/// question here: <see cref="IPermitAuthorityService.EvaluateApproverEligibilityAsync"/> (role, competency, certification) for the permit, module and action, decided by
/// <see cref="IsEligible"/>. Only the wording differs, as before: a command answers with its refusal, the page lists the details of the failed checks. A flow check of the
/// permit flow (SCRUM-1328) must call <see cref="RefusalAsync"/> too, never a copy of the rule.
/// </summary>
public static class PermitAuthority
{
    /// <summary>The refusal of a command when no failed check names a reason (the text the operations gave).</summary>
    public const string NotAllowed = "The permit authority rules do not allow this action.";

    /// <summary>The eligibility of the actor for <paramref name="action"/> of <paramref name="module"/> on the permit (no user: user id 0, as before).</summary>
    public static Task<ExecutionGateResultDto> EvaluateAsync(IPermitAuthorityService authority, int? userId, int? employeeId, IReadOnlyList<string> roles, int permitId, string module, string action)
        => authority.EvaluateApproverEligibilityAsync(userId ?? 0, employeeId, roles, permitId, module, action);

    /// <summary>Whether the evaluation allows the action (the service answers "Eligible" or "Blocked").</summary>
    public static bool IsEligible(ExecutionGateResultDto result) => string.Equals(result.Result, "Eligible", StringComparison.OrdinalIgnoreCase);

    /// <summary>The refusal of a command (null: allowed): the failed checks as "name: detail", joined by " | ".</summary>
    public static async Task<string?> RefusalAsync(IPermitAuthorityService authority, int? userId, int? employeeId, IReadOnlyList<string> roles, int permitId, string module, string action)
    {
        var result = await EvaluateAsync(authority, userId, employeeId, roles, permitId, module, action);
        if (IsEligible(result)) return null;
        var failed = result.Checks.Where(c => !c.Passed).Select(c => string.IsNullOrWhiteSpace(c.Detail) ? c.Name : c.Name + ": " + c.Detail).ToList();
        return failed.Count == 0 ? NotAllowed : string.Join(" | ", failed);
    }

    /// <summary>The notice of the details page (null: allowed): the details of the failed checks, joined by "; ".</summary>
    public static async Task<string?> NoticeAsync(IPermitAuthorityService authority, int? userId, int? employeeId, IReadOnlyList<string> roles, int permitId, string module, string action)
    {
        var result = await EvaluateAsync(authority, userId, employeeId, roles, permitId, module, action);
        return IsEligible(result) ? null : string.Join("; ", result.Checks.Where(c => !c.Passed).Select(c => c.Detail));
    }
}
