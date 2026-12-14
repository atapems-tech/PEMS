using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Supply;

// SCRUM-1325 (W2-S): the purchase-order approval authority as the check function of a flow step ("check": "supply.check-po-approver-authority"). The responsibility is the role the order's
// authority rule routed it to (PurchaseOrder.ApproverRole); this check answers with the one rule the approval itself runs (PoAuthority.ApproveRefusal, pitfall 7), so a flow, the details page
// and PurchaseOrderApprovalService.ApproveAsync cannot drift apart. It reads the order by the step's record id and never writes. The approval stays on PurchaseOrderApprovalService and its
// WorkflowPlatform instance until the approval flow is cut over (W3, with PurchaseOrderApprovalWorkflowSeeder).
public sealed class PurchaseOrderApproverAuthorityCheck : NamedCommand
{
    public override string Name => "supply.check-po-approver-authority";

    /// <summary>The permission of the old Approve operation (the order's own authority decides the rest).</summary>
    protected override string? Right => "PurchaseOrder.View";

    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var db = call.Services.GetRequiredService<PEMSDbContext>();
        var po = await db.PurchaseOrders.AsNoTracking().Where(p => p.PoId == call.RecordId && p.IsActive)
            .Select(p => new { p.Status, p.ApproverRole, p.CreatedBy, p.SubmittedByUserName }).FirstOrDefaultAsync(ct);
        if (po is null) return Answer(call, false, "Po_Err_NotFound", null, null);
        var refusal = PoAuthority.ApproveRefusal(po.Status, po.ApproverRole, po.CreatedBy, po.SubmittedByUserName, call.Roles, call.UserName);
        return refusal is null ? NamedFunctionResult.Done : Answer(call, false, refusal, null, null);
    }
}
