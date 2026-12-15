using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Functions.Permits;

/// <summary>The one row of the permit page: the head, what the user can do next (the flags drive the row actions) and the notices of the authority checks that would refuse an action.</summary>
public sealed record PermitHeadRow(int Id, string PermitNumber, string Title, string PermitType, string Status, string Priority, string Description, string Equipment, string Location, string WorkOrder,
    string RequestedBy, string Issuer, string Receiver, DateTime? ValidFrom, DateTime? ValidTo, DateTime? ClosedDate, string CancellationReason, string RevocationReason,
    string NextStatus, bool CanSubmitForApproval, bool CanRespond, bool GateEligible, bool CanEmergencyOverride, string Notices);

public sealed record PermitApprovalRow(int Id, string Stage, string Status, string Owner, DateTime? Started, DateTime? Completed);
public sealed record PermitApprovalHistoryRow(DateTime ActionDate, string ActionType, string FromStage, string ToStage, string Decision, string Role, string Comment);
public sealed record PermitIsolationRow(int Id, int PermitId, string EnergyType, string Location, string RequiredState, string Method, string LockNumber, string TagNumber, string Status, string Equipment,
    string IsolatedBy, DateTime? IsolatedDate, string VerifiedBy, DateTime? VerifiedDate, bool PermitOpen);
public sealed record PermitGasTestRow(int Id, int PermitId, string Location, DateTime TestedAt, string Tester, string Instrument, string CalibrationStatus, string Status, DateTime? ValidUntil, bool IsExpired,
    string Readings, string InvalidationReason, bool CanInvalidate);
public sealed record PermitSimopsConflictRow(int Id, int PermitId, string OtherPermit, int OtherPermitId, string Basis, string Severity, string Status, string RaisedBy, string Notes);
public sealed record PermitSimopsCandidateRow(int Id, int PermitId, string PermitNumber, string Title, string PermitType, string Status, string Equipment, string MatchBasis, string TimeWindow, bool HasConflict);
public sealed record PermitCandidateWorkOrderRow(int Id, string WorkOrderNumber, string Equipment, DateTime? StartDate, DateTime? CompletionDate);
public sealed record PermitHandoverRow(int Id, int HandoverId, string Status, DateTime? PreparedDate);
public sealed record PermitGateCheckRow(int Id, string Category, string Name, bool Passed, string Detail, bool Advisory);
public sealed record PermitGateDecisionRow(int Id, string FromStatus, string ToStatus, string Result, string Actor, DateTime DecisionDate, bool IsEmergencyOverride, string Reason);

/// <summary>
/// SCRUM-1329 (W3-M): in the named-function home of the module permits: the operations of the area PermitDetails, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-817: the reads of the permit details page (formerly PermitController.Details). Every read checks that the permit exists (an unknown permit gives no rows) and nothing changes data.
/// Contract: SCRUM-817: the permit details page (the former PermitController.Details) as read operations: the head with what the user may do next, the approval chain and its history, the isolation points, the gas tests, SIMOPS conflicts and candidates, the shift handover backlinks, the execution gate and its decisions, and the status history. The commands were already actions; nothing here changes data. The permit id is the parameter of every read (the filter of the child grid of the page).
/// </summary>
public sealed class PermitDetailsFunctions(IPermitService permits, IRoleModuleActionService actions, ICurrentUserService currentUser, IWorkflowRuntime runtime, IIsolationService isolation,
    IGasTestService gasTests, ISimopsService simops, IExecutionGateService gate, IPermitAuthorityService authority, PEMSDbContext context)
{
    private const string BusinessObjectType = PEMS.Persistence.Seed.PermitApprovalWorkflowSeeder.BusinessObjectType;

    // Draft to Submitted and Approved to Issued; the step to Active only goes through the execution gate
    private static readonly Dictionary<string, string> NextStatusMap = new() { ["Draft"] = "Submitted", ["Approved"] = "Issued", ["Issued"] = "Active", ["Suspended"] = "Active" };

    private static string Text(string? s) => s ?? string.Empty;

    private async Task<int?> EmployeeIdAsync() =>
        currentUser.UserId.HasValue ? await context.Users.Where(u => u.Id == currentUser.UserId.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync() : null;

    private bool RoleMatchesMe(string? assignedRoles) =>
        assignedRoles != null && assignedRoles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(r => currentUser.Roles.Contains(r));

    // SCRUM-1329: the notice of a refused action is the one permit authority check the command runs (PermitAuthority, pitfall 7)
    private Task<string?> NoticeAsync(int userId, int? employeeId, List<string> roles, int id, string module, string action)
        => PermitAuthority.NoticeAsync(authority, userId, employeeId, roles, id, module, action);

    [PEMS.Application.Common.PemsOperation("PermitDetails", "Head", "Permit.View")]
    public async Task<List<PermitHeadRow>> HeadAsync(int id)
    {
        var p = await permits.GetDetailsAsync(id);
        if (p is null) return [];
        var next = NextStatusMap.TryGetValue(p.Status, out var n) && n != "Active" ? n : string.Empty;
        var instance = await runtime.GetInstanceAsync(BusinessObjectType, id);
        var userId = currentUser.UserId ?? 0;
        var employeeId = await EmployeeIdAsync();
        var roles = currentUser.Roles.ToList();

        // the authority and competency engine is asked only for the actions the page can show, and only to explain a refusal before the click (the commands check it again)
        var notices = new List<string>();
        var canRespond = instance is { Status: "Running" } && instance.PendingStages.Any(s => RoleMatchesMe(s.AssignedToRole));
        if (canRespond)
        {
            var approve = await NoticeAsync(userId, employeeId, roles, id, "Permit", "Approve");
            var reject = await NoticeAsync(userId, employeeId, roles, id, "Permit", "Reject");
            if (approve is not null) notices.Add("Approve: " + approve);
            if (reject is not null) notices.Add("Reject: " + reject);
        }
        if (p.Status == "Active")
        {
            var close = await NoticeAsync(userId, employeeId, roles, id, "Permit", "Close");
            if (close is not null) notices.Add("Close: " + close);
        }
        var points = await isolation.GetForPermitAsync(id);
        if (points.Any(x => x.Status == "Isolated"))
        {
            var verify = await NoticeAsync(userId, employeeId, roles, id, "LOTO", "Verify");
            if (verify is not null) notices.Add("LOTO verify: " + verify);
        }
        var conflicts = await simops.GetConflictsForPermitAsync(id);
        foreach (var (status, action) in new[] { ("Potential", "Confirm"), ("Confirmed", "Resolve") })
            if (conflicts.Any(c => c.Status == status))
            {
                var simopsNotice = await NoticeAsync(userId, employeeId, roles, id, "Simops", action);
                if (simopsNotice is not null) notices.Add("SIMOPS " + action + ": " + simopsNotice);
            }
        if (conflicts.Any(c => c.Status is "Potential" or "Confirmed"))
        {
            var acceptRisk = await NoticeAsync(userId, employeeId, roles, id, "Simops", "AcceptRisk");
            if (acceptRisk is not null) notices.Add("SIMOPS accept risk: " + acceptRisk);
        }

        var gateEligible = p.Status is "Issued" or "Suspended" && (await gate.EvaluateAsync(id)).Result == "Eligible";
        var canOverride = p.Status is "Issued" or "Suspended" && await actions.HasActionAsync(currentUser.Roles, "ExecutionGate", "EmergencyOverride");
        return [new PermitHeadRow(p.PermitId, p.PermitNumber, p.Title, p.PermitType, p.Status, p.Priority, Text(p.Description), Text(p.EquipmentTagNumber), Text(p.FunctionalLocationBreadcrumb), Text(p.WorkOrderNumber),
            p.RequestedByName, Text(p.IssuerName), Text(p.ReceiverName) + (string.IsNullOrWhiteSpace(p.ReceiverPersonnelType) || p.ReceiverPersonnelType == "Internal" ? "" : " (" + p.ReceiverPersonnelType + (string.IsNullOrWhiteSpace(p.ReceiverVendorName) ? "" : ", " + p.ReceiverVendorName) + ")"),
            p.ValidFrom, p.ValidTo, p.ClosedDate, Text(p.CancellationReason), Text(p.RevocationReason), next, p.Status == "Submitted" && instance == null, canRespond, gateEligible, canOverride, string.Join(Environment.NewLine, notices))];
    }

    [PEMS.Application.Common.PemsOperation("PermitDetails", "Approval", "Permit.View")]
    public async Task<List<PermitApprovalRow>> ApprovalAsync(int id)
    {
        var instance = await runtime.GetInstanceAsync(BusinessObjectType, id);
        if (instance is null) return [];
        return [new PermitApprovalRow(instance.WorkflowInstanceId, Text(instance.CurrentStageName), instance.Status,
            string.Join(" / ", instance.PendingStages.Select(s => s.AssignedToRole).Where(r => !string.IsNullOrWhiteSpace(r))), instance.StartDate, instance.CompletionDate)];
    }

    [PEMS.Application.Common.PemsOperation("PermitDetails", "ApprovalHistory", "Permit.View")]
    public async Task<List<PermitApprovalHistoryRow>> ApprovalHistoryAsync(int id)
    {
        var instance = await runtime.GetInstanceAsync(BusinessObjectType, id);
        if (instance is null) return [];
        return (await runtime.GetHistoryAsync(instance.WorkflowInstanceId)).Select(h => new PermitApprovalHistoryRow(h.ActionDate, h.ActionType, Text(h.FromStageName), Text(h.ToStageName), Text(h.Decision), Text(h.Role), Text(h.Comment))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PermitDetails", "Isolation", "Permit.View")]
    public async Task<List<PermitIsolationRow>> IsolationAsync(int id)
    {
        var p = await permits.GetDetailsAsync(id);
        var open = p is not null && p.Status is not ("Closed" or "Cancelled" or "Rejected" or "Revoked");
        return (await isolation.GetForPermitAsync(id)).Select(x => new PermitIsolationRow(x.IsolationPointId, x.PermitId, x.EnergyType, x.Location, Text(x.RequiredIsolationState), Text(x.IsolationMethod), Text(x.LockNumber), Text(x.TagNumber),
            x.Status, Text(x.EquipmentTagNumber), Text(x.IsolatedByName), x.IsolatedDate, Text(x.VerifiedByName), x.VerifiedDate, open)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PermitDetails", "GasTests", "Permit.View")]
    public async Task<List<PermitGasTestRow>> GasTestsAsync(int id) =>
        (await gasTests.GetForPermitAsync(id)).Select(g => new PermitGasTestRow(g.GasTestId, g.PermitId, g.Location, g.TestedAt, Text(g.TesterName),
            string.IsNullOrWhiteSpace(g.InstrumentTag) ? "" : g.InstrumentTag, g.InstrumentCalibrationStatus, g.Status, g.ValidUntil, g.IsExpired,
            string.Join("; ", g.Readings.Select(r => $"{r.Parameter} {r.Value} {r.Unit} ({r.Result})")), Text(g.InvalidationReason), g.Status != "Invalidated")).ToList();

    [PEMS.Application.Common.PemsOperation("PermitDetails", "SimopsConflicts", "Permit.View")]
    public async Task<List<PermitSimopsConflictRow>> SimopsConflictsAsync(int id) =>
        (await simops.GetConflictsForPermitAsync(id)).Select(c =>
        {
            var otherIsB = c.PermitAId == id;
            var notes = c.Status == "Resolved" ? Text(c.ResolutionNotes) : c.AcceptedDate.HasValue ? Text(c.AcceptanceJustification) : "";
            return new PermitSimopsConflictRow(c.SimopsConflictId, id, otherIsB ? c.PermitBNumber : c.PermitANumber, otherIsB ? c.PermitBId : c.PermitAId, c.ConflictBasis, c.Severity, c.Status, Text(c.RaisedByName), notes);
        }).ToList();

    [PEMS.Application.Common.PemsOperation("PermitDetails", "SimopsCandidates", "Permit.View")]
    public async Task<List<PermitSimopsCandidateRow>> SimopsCandidatesAsync(int id) =>
        (await simops.GetCandidatesForPermitAsync(id)).Select(c => new PermitSimopsCandidateRow(c.PermitId, id, c.PermitNumber, c.Title, c.PermitType, c.Status, Text(c.EquipmentTagNumber), c.MatchBasis,
            c.TimeWindowKnown ? (c.TimeOverlapConfirmed ? "Overlap confirmed" : "No overlap") : "Unknown", c.ExistingConflictId != null)).ToList();

    [PEMS.Application.Common.PemsOperation("PermitDetails", "CandidateWorkOrders", "Permit.View")]
    public async Task<List<PermitCandidateWorkOrderRow>> CandidateWorkOrdersAsync(int id) =>
        (await simops.GetCandidateWorkOrdersForPermitAsync(id)).Select(w => new PermitCandidateWorkOrderRow(w.WorkOrderId, w.WorkOrderNumber, Text(w.EquipmentTagNumber), w.StartDate, w.CompletionDate)).ToList();

    [PEMS.Application.Common.PemsOperation("PermitDetails", "Handovers", "Permit.View")]
    public async Task<List<PermitHandoverRow>> HandoversAsync(int id) =>
        (await context.ShiftHandoverItems.AsNoTracking().Include(x => x.ShiftHandover).Where(x => x.ReferenceType == "Permit" && x.ReferenceId == id)
            .Select(x => new { x.ShiftHandoverId, x.ShiftHandover!.Status, x.ShiftHandover.PreparedDate }).Distinct().ToListAsync())
        .Select(h => new PermitHandoverRow(h.ShiftHandoverId, h.ShiftHandoverId, h.Status, h.PreparedDate)).ToList();

    [PEMS.Application.Common.PemsOperation("PermitDetails", "GateChecks", "Permit.View")]
    public async Task<List<PermitGateCheckRow>> GateChecksAsync(int id)
    {
        var p = await permits.GetDetailsAsync(id);
        if (p is null || p.Status is not ("Issued" or "Suspended")) return [];
        var result = await gate.EvaluateAsync(id);
        var i = 0;
        return result.Checks.Select(c => new PermitGateCheckRow(++i, c.Category, c.Name, c.Passed, c.Detail, false))
            .Concat(result.AdvisoryNotes.Select(a => new PermitGateCheckRow(++i, a.Category, a.Name, a.Passed, a.Detail, true))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PermitDetails", "GateDecisions", "Permit.View")]
    public async Task<List<PermitGateDecisionRow>> GateDecisionsAsync(int id)
    {
        var i = 0;
        return (await gate.GetDecisionsForPermitAsync(id)).Select(d => new PermitGateDecisionRow(++i, d.FromStatus, d.ToStatus, d.Result, Text(d.ActorName), d.DecisionDate, d.IsEmergencyOverride,
            Text(d.IsEmergencyOverride ? d.EmergencyReason : d.BlockingReasonsSummary))).ToList();
    }
}
