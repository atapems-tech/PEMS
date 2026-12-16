using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Supply;

/// <summary>One purchase order of the list.</summary>
public sealed record PurchaseOrderRow(int PoId, string PoNumber, string Project, string Vendor, string Contract, string Description, decimal? Value, string Status, int VdrItems);

/// <summary>The head of one purchase order with its approval route (one row).</summary>
public sealed record PurchaseOrderDetailRow(int PoId, string PoNumber, string Project, string Vendor, string Contract, string Description, decimal? Value, string Status, string Currency, decimal Total, string Requisition,
    string ApproverRole, int? AuthorityLevel, DateTime? SubmittedAt, string SubmittedBy, DateTime? ApprovedAt, string ApprovedBy, string RejectionReason, string CreatedBy, bool RouteInvalid, bool ResponsibleNotSet,
    int? MaterialRequisitionId = null, PurchaseOrderDetailFlags? Flags = null)
{
    // SCRUM-940 (Typed Baseline): the baseline details page offered each command only to the user and in the status it belongs to; the record view gates its actions on these.
    public bool CanEditLines => Flags?.CanEditLines ?? false;
    public bool CanAddFromMr => Flags?.CanAddFromMr ?? false;
    public bool CanSubmit => Flags?.CanSubmit ?? false;
    public bool CanRoute => Flags?.CanRoute ?? false;
    public bool CanApprove => Flags?.CanApprove ?? false;
    public bool CanReject => Flags?.CanReject ?? false;
    public bool CanIssue => Flags?.CanIssue ?? false;
    /// <summary>The user created or submitted this order and holds the approver role: the separation-of-duties note replaces Approve.</summary>
    public bool OwnOrderNote => Flags?.OwnOrderNote ?? false;
    /// <summary>The reason of the last rejection, shown on a Draft order only.</summary>
    public string ReturnedBecause => Status == "Draft" ? RejectionReason : "";
}

/// <summary>SCRUM-940: what the current user may do on one purchase order (computed by the Detail operation from the roles, the user name and the approval route).</summary>
public sealed record PurchaseOrderDetailFlags(bool CanEditLines, bool CanAddFromMr, bool CanSubmit, bool CanRoute, bool CanApprove, bool CanReject, bool CanIssue, bool OwnOrderNote);

/// <summary>One line of the order.</summary>
public sealed record PurchaseOrderLineRow(int PurchaseOrderLineId, int LineNo, string Description, string PartNumber, bool InCatalogue, decimal Quantity, string Unit, decimal UnitPrice, decimal LineAmount, DateTime? RequiredDate,
    bool IsStockLine, string CommodityGroup, string Warehouse, string FreeTextReason);


// The purchase order (SCRUM-741) as operations: the reads are what PurchaseOrderController showed (list, head with the approval route, lines, receiving) and the lookups of its forms; the create commands keep the
// access-control record behind the separation-of-duties rule (the creator may not approve or issue); the line, submit, route, approve, reject and inspection-release commands are the operations marked on
// IPurchaseOrderApprovalService and IPurchaseOrderReceivingService; issue is marked on IPurchaseOrderService and runs under the strict access guard.
/// <summary>SCRUM-741: what PurchaseOrderController showed and did on create, as operations over the purchase-order services.</summary>
public sealed class PurchaseOrders(IPurchaseOrderService orders, IPurchaseOrderApprovalService approval, IPurchaseOrderReceivingService receiving, IAccessControlService access, PEMSDbContext context, IPermissionService permissions)
{
    private static ReportChoiceRow Choice(int id, string label) => new(id.ToString(CultureInfo.InvariantCulture), label);

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "List", "PurchaseOrder.View")]
    public async Task<List<PurchaseOrderRow>> ListAsync()
        => (await orders.GetAllAsync()).Select(p => new PurchaseOrderRow(p.PoId, p.PoNumber, p.ProjectName, p.VendorName, p.ContractNo ?? "", p.Description ?? "", p.Value, p.Status, p.VDRItemsCount)).ToList();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Detail", "PurchaseOrder.View")]
    public async Task<List<PurchaseOrderDetailRow>> DetailAsync(int id, List<string>? userRoles = null, string? userName = null)
    {
        var p = await orders.GetByIdAsync(id);
        if (p is null) return [];
        var a = await approval.GetAsync(id);
        return [new PurchaseOrderDetailRow(p.PoId, p.PoNumber, p.ProjectName, p.VendorName, p.ContractNo ?? "", p.Description ?? "", p.Value, p.Status, a?.Currency ?? "", a?.Total ?? 0m, a?.MaterialRequisitionNumber ?? "",
            a?.ApproverRole ?? "", a?.AuthorityRuleLevel, a?.SubmittedAt, a?.SubmittedBy ?? "", a?.ApprovedAt, a?.ApprovedBy ?? "", a?.RejectionReason ?? "", a?.CreatedBy ?? "", a?.RouteInvalid ?? false, a?.ResponsibleNotSet ?? false,
            a?.MaterialRequisitionId, await FlagsAsync(p.Status, a, userRoles, userName))];
    }

    /// <summary>SCRUM-940: the rules of the baseline PurchaseOrder/Details view and controller (CanEdit, CanIssue, the approver role, the separation of duties), unchanged.</summary>
    private async Task<PurchaseOrderDetailFlags?> FlagsAsync(string status, PoApprovalView? a, List<string>? roles, string? userName)
    {
        if (roles is null) return null;
        var canIssue = status == "Approved" && await permissions.HasPermissionAsync(roles, "PurchaseOrder", "Approve");
        if (a is null) return new(false, false, false, false, false, false, canIssue, false);
        var canEdit = await permissions.HasPermissionAsync(roles, "PurchaseOrder", "Edit");
        var isDraft = a.Status == "Draft";
        var isSubmitted = a.Status == "Submitted";
        var holdsRole = a.ApproverRole is not null && roles.Contains(a.ApproverRole, StringComparer.OrdinalIgnoreCase);
        // SCRUM-1325: Approve and the separation-of-duties note come from the one authority check the approval runs (PoAuthority, pitfall 7), never a copy of its rules
        var refusal = PoAuthority.ApproveRefusal(a.Status, a.ApproverRole, a.CreatedBy, a.SubmittedBy, roles, userName);
        var stuck = a.ResponsibleNotSet || a.RouteInvalid;
        var canAddFromMr = isDraft && canEdit && (await approval.GetRequisitionsForPoAsync()).Count > 0;
        return new(isDraft && canEdit, canAddFromMr, isDraft && canEdit && a.Lines.Count > 0, stuck && canEdit, refusal is null,
            isSubmitted && (holdsRole || (stuck && canEdit)), canIssue, refusal == PoAuthority.SeparationOfDuties);
    }

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Lines", "PurchaseOrder.View")]
    public async Task<List<PurchaseOrderLineRow>> LinesAsync(int id)
        => (await approval.GetAsync(id))?.Lines.Select(l => new PurchaseOrderLineRow(l.PurchaseOrderLineId, l.LineNo, l.Description, l.PartNumber ?? "", l.IsCatalogued, l.Quantity, l.Unit ?? "", l.UnitPrice, l.LineAmount, l.RequiredDate,
            l.IsStockLine, l.CommodityGroup ?? "", l.WarehouseCode ?? "", l.FreeTextReason ?? "")).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Receiving", "PurchaseOrder.View")]
    public async Task<List<PurchaseOrderReceivingRow>> ReceivingAsync(int id)
        => (await receiving.GetPoLinesAsync(id)).Select(l => new PurchaseOrderReceivingRow(l.PurchaseOrderLineId, l.LineNo, l.Description, l.MaterialCode ?? "", l.WarehouseCode ?? "", l.Ordered, l.Received, l.InQc, l.Accepted, l.OnHold,
            l.Outstanding, l.OverReceived, l.InspectionRequired, l.InspectionReleasedAt, l.InspectionTestPlanNumber ?? "")).ToList();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Projects", "PurchaseOrder.Create")]
    public async Task<List<ReportChoiceRow>> ProjectsAsync()
        => (await context.Projects.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.ProjectId, x.ProjectName }).ToListAsync()).Select(x => Choice(x.ProjectId, x.ProjectName)).ToList();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Vendors", "PurchaseOrder.Create")]
    public async Task<List<ReportChoiceRow>> VendorsAsync()
        => (await context.Vendors.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.VendorId, x.Name }).ToListAsync()).Select(x => Choice(x.VendorId, x.Name)).ToList();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Contracts", "PurchaseOrder.Create")]
    public async Task<List<ReportChoiceRow>> ContractsAsync()
        => (await context.Contracts.AsNoTracking().Select(x => new { x.ContractId, x.ContractNo }).ToListAsync()).Select(x => Choice(x.ContractId, x.ContractNo)).ToList();

    /// <summary>The requisitions that may feed a purchase order.</summary>
    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Requisitions", "PurchaseOrder.View")]
    public async Task<List<ReportChoiceRow>> RequisitionsAsync()
        => (await approval.GetRequisitionsForPoAsync()).Select(r => Choice(r.Id, $"{r.Number} - {r.Description}")).ToList();

    private Task RecordCreationAsync(int? userId, string? ip, int id)
        => userId.HasValue
            ? access.AuthorizeAsync(new AccessControlRequest { UserId = userId.Value, ResourceName = "PurchaseOrder", ActionName = "Create", ResourceId = id.ToString(CultureInfo.InvariantCulture), IpAddress = ip })
            : Task.CompletedTask;

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Create", "PurchaseOrder.Create")]
    public async Task<(bool Success, string? Error)> CreateAsync(string poNumber, int projectId, int vendorId, int? contractId, string? description, decimal? value, int? userId, string? ip)
    {
        int id;
        try { id = await orders.CreateAsync(poNumber, projectId, vendorId, contractId, description, value); }
        catch (InvalidOperationException ex) { return (false, ex.Message); }   // a duplicate or empty number, an invalid amount: a readable refusal
        await RecordCreationAsync(userId, ip, id);   // the creator row of the separation-of-duties policy (Create and Approve)
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "CreateFromRequisition", "PurchaseOrder.Create")]
    public async Task<PoResult> CreateFromRequisitionAsync(int mrId, int vendorId, string currency, string? poNumber, PoActor actor, int? userId, string? ip)
    {
        var r = await approval.CreateFromRequisitionAsync(mrId, vendorId, currency, poNumber, actor);
        if (r.Success && r.Id.HasValue) await RecordCreationAsync(userId, ip, r.Id.Value);
        return r;
    }
}
