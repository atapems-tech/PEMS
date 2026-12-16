using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Functions.Permits;

public sealed record PermitRow(int PermitId, string PermitNumber, string PermitType, string Title, string Status, string Priority, string Equipment, string WorkOrder, string Issuer, string Receiver, DateTime? ValidFrom, DateTime? ValidTo, DateTime CreatedDate,
    string? CurrentStage = null, DateTime? WaitingSince = null);   // SCRUM-942: the baseline "waiting for my approval" columns (stage, since when)

/// <summary>
/// SCRUM-1329 (W3-M): in the named-function home of the module permits: the operations of the area Permit, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-734: the list and the commands of PermitController (it combined the workflow runtime and the context inline), as operations.
/// Contract: The permit to work (SCRUM-734) as operations: the list (a status filter, or only the permits waiting for the user's approval, longest waiting first), the choices of the create form, a new permit, the plain status steps (submit, issue), the response to the approval step and closing a permit. The approval response and the close are run by an action definition with <c>stepUp</c> (the security key); the operations then check the permit authority eligibility like the controller did. The details page (it combines the isolation points, the gas tests, SIMOPS, the execution gate and the approval chain) stays on PermitController.
/// </summary>
public sealed class PermitFunctions(IPermitService permits, IFunctionalLocationService locations, IWorkflowRuntime runtime, IPermitAuthorityService authority, IRoleModuleActionService actions, PEMSDbContext context)
{
    private static readonly Dictionary<string, string> NextStatus = new() { ["Draft"] = "Submitted", ["Approved"] = "Issued", ["Issued"] = "Active", ["Suspended"] = "Active" };
    private static PermitRow Row(PermitListDto p) => new(p.PermitId, p.PermitNumber, p.PermitType, p.Title, p.Status, p.Priority, p.EquipmentTagNumber ?? "", p.WorkOrderNumber ?? "", p.IssuerName ?? "", p.ReceiverName ?? "", p.ValidFrom, p.ValidTo, p.CreatedDate);

    [PEMS.Application.Common.PemsOperation("PermitPage", "List", "Permit.View")]
    public async Task<List<PermitRow>> PermitsAsync(List<string> userRoles, int? employeeId, string? status = null, bool pendingMyApproval = false)
    {
        status = string.IsNullOrWhiteSpace(status) ? null : status;
        if (!pendingMyApproval) return (await permits.GetPagedListAsync(status, 1, 500)).Items.Select(Row).ToList();
        // the waiting permits come from the workflow runtime (already limited to this user's queue), longest waiting first; only then the rows are read
        if (employeeId is not int emp) return [];
        var pending = (await runtime.GetPendingTasksAsync(emp, userRoles)).Where(t => t.BusinessObjectType == "Permit").GroupBy(t => t.BusinessObjectId).ToDictionary(g => g.Key, g => g.First());
        if (pending.Count == 0) return [];
        var matching = (await permits.GetActiveIdsMatchingAsync(pending.Keys.ToList(), status)).ToHashSet();
        var ordered = pending.Where(kv => matching.Contains(kv.Key)).OrderBy(kv => kv.Value.AssignedDate).ThenBy(kv => kv.Key).Select(kv => kv.Key).Take(500).ToList();
        var byId = (await permits.GetByIdsAsync(ordered)).ToDictionary(x => x.PermitId);
        return ordered.Where(byId.ContainsKey).Select(id => Row(byId[id]) with { CurrentStage = pending[id].StageName, WaitingSince = pending[id].AssignedDate }).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PermitPage", "TypeChoices", "Permit.Create")]
    public Task<List<ReportChoiceRow>> TypeChoicesAsync() => Task.FromResult(PermitService.ValidPermitTypes.Select(x => new ReportChoiceRow(x, x)).ToList());
    [PEMS.Application.Common.PemsOperation("PermitPage", "LocationChoices", "Permit.Create")]
    public async Task<List<ReportChoiceRow>> LocationChoicesAsync() => (await locations.GetPickerListAsync()).Select(x => new ReportChoiceRow(x.FunctionalLocationId.ToString(CultureInfo.InvariantCulture), x.Code + " " + x.PathBreadcrumb)).ToList();
    [PEMS.Application.Common.PemsOperation("PermitPage", "ReceiverChoices", "Permit.Create")]
    public async Task<List<ReportChoiceRow>> ReceiverChoicesAsync() => (await context.Employees.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.FirstName).Select(x => new { x.EmployeeId, x.FirstName, x.LastName, x.PersonnelType }).ToListAsync())
        .Select(x => new ReportChoiceRow(x.EmployeeId.ToString(CultureInfo.InvariantCulture), x.FirstName + " " + x.LastName + " (" + x.PersonnelType + ")")).ToList();

    [PEMS.Application.Common.PemsOperation("PermitPage", "Create", "Permit.Create")]
    public async Task<(bool Success, string? Error)> CreateAsync(int? employeeId, string permitType, string title, string priority, string? description = null, int? equipmentId = null, int? functionalLocationId = null, int? workOrderId = null,
        int? permitReceiverEmployeeId = null, DateTime? validFrom = null, DateTime? validTo = null)
    {
        if (employeeId is not int emp) return (false, "کارمند مرتبط با این کاربر پیدا نشد.");
        var (success, error, _) = await permits.CreateAsync(permitType, title, description, emp, equipmentId, functionalLocationId, workOrderId, permitReceiverEmployeeId, priority, validFrom, validTo);
        return (success, error);
    }

    /// <summary>Draft to Submitted and Approved to Issued (the step to Active only goes through the execution gate).</summary>
    [PEMS.Application.Common.PemsOperation("PermitPage", "AdvanceStatus")]
    public async Task<(bool Success, string? Error)> AdvanceStatusAsync(List<string> userRoles, int? employeeId, int id, string? reason = null)
    {
        var permit = await permits.GetDetailsAsync(id);
        if (permit is null) return (false, "NotFound");
        if (!NextStatus.TryGetValue(permit.Status, out var next)) return (false, "این Permit در وضعیت نهایی است.");
        // Issued or Suspended to Active is refused here: it must go through the execution gate (the server never relies on a hidden button)
        if (next == "Active") return (false, "گذار به Active باید از طریق Execution Gate (Start Work) انجام شود.");
        var required = next == "Issued" ? "Issue" : "Submit";
        if (!await actions.HasActionAsync(userRoles, "Permit", required)) throw new UnauthorizedAccessException();
        return await permits.AdvanceStatusAsync(id, next, reason, employeeId);
    }

    // SCRUM-1329: the one permit authority check (PermitAuthority, pitfall 7), the same the details page asks for its notices
    private Task<string?> EligibilityErrorAsync(List<string> roles, int? userId, int? employeeId, int permitId, string action)
        => PermitAuthority.RefusalAsync(authority, userId, employeeId, roles, permitId, "Permit", action);

    // two layers: the module action (may this role approve or reject a permit at all) and the workflow (is it exactly this role's stage), plus the permit authority eligibility; the security key is the stepUp of the action
    [PEMS.Application.Common.PemsOperation("PermitPage", "RespondApproval")]
    public async Task<(bool Success, string? Error)> RespondApprovalAsync(List<string> userRoles, int? userId, int? employeeId, string? ip, string? userAgent, int id, string decision, string? comment = null)
    {
        var required = decision == "Approve" ? "Approve" : "Reject";
        if (!await actions.HasActionAsync(userRoles, "Permit", required)) throw new UnauthorizedAccessException();
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, id, required);
        if (refused is not null) return (false, refused);
        return await permits.RespondApprovalAsync(id, decision, comment, employeeId, userRoles, ip, userAgent);
    }

    [PEMS.Application.Common.PemsOperation("PermitPage", "Close", "Permit.Close")]
    public async Task<(bool Success, string? Error)> CloseAsync(List<string> userRoles, int? userId, int? employeeId, int id, string? reason = null)
    {
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, id, "Close");
        return refused is not null ? (false, refused) : await permits.AdvanceStatusAsync(id, "Closed", reason, employeeId);
    }
}
