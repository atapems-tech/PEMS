using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

/// <summary>SCRUM-741: what PurchaseOrderController showed and did on create, as operations over the purchase-order services.</summary>
public sealed class PurchaseOrderOperations(IPurchaseOrderService orders, IPurchaseOrderApprovalService approval, IPurchaseOrderReceivingService receiving, IAccessControlService access, PEMSDbContext context, IPermissionService permissions) : IPurchaseOrderOperations
{
    private static ReportChoiceRow Choice(int id, string label) => new(id.ToString(CultureInfo.InvariantCulture), label);

    public async Task<List<PurchaseOrderRow>> ListAsync()
        => (await orders.GetAllAsync()).Select(p => new PurchaseOrderRow(p.PoId, p.PoNumber, p.ProjectName, p.VendorName, p.ContractNo ?? "", p.Description ?? "", p.Value, p.Status, p.VDRItemsCount)).ToList();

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
        var isOwn = !string.IsNullOrEmpty(userName) && (string.Equals(userName, a.CreatedBy, StringComparison.OrdinalIgnoreCase) || string.Equals(userName, a.SubmittedBy, StringComparison.OrdinalIgnoreCase));
        var stuck = a.ResponsibleNotSet || a.RouteInvalid;
        var canAddFromMr = isDraft && canEdit && (await approval.GetRequisitionsForPoAsync()).Count > 0;
        return new(isDraft && canEdit, canAddFromMr, isDraft && canEdit && a.Lines.Count > 0, stuck && canEdit, isSubmitted && holdsRole && !isOwn,
            isSubmitted && (holdsRole || (stuck && canEdit)), canIssue, isSubmitted && holdsRole && isOwn);
    }

    public async Task<List<PurchaseOrderLineRow>> LinesAsync(int id)
        => (await approval.GetAsync(id))?.Lines.Select(l => new PurchaseOrderLineRow(l.PurchaseOrderLineId, l.LineNo, l.Description, l.PartNumber ?? "", l.IsCatalogued, l.Quantity, l.Unit ?? "", l.UnitPrice, l.LineAmount, l.RequiredDate,
            l.IsStockLine, l.CommodityGroup ?? "", l.WarehouseCode ?? "", l.FreeTextReason ?? "")).ToList() ?? [];

    public async Task<List<PurchaseOrderReceivingRow>> ReceivingAsync(int id)
        => (await receiving.GetPoLinesAsync(id)).Select(l => new PurchaseOrderReceivingRow(l.PurchaseOrderLineId, l.LineNo, l.Description, l.MaterialCode ?? "", l.WarehouseCode ?? "", l.Ordered, l.Received, l.InQc, l.Accepted, l.OnHold,
            l.Outstanding, l.OverReceived, l.InspectionRequired, l.InspectionReleasedAt, l.InspectionTestPlanNumber ?? "")).ToList();

    public async Task<List<ReportChoiceRow>> ProjectsAsync()
        => (await context.Projects.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.ProjectId, x.ProjectName }).ToListAsync()).Select(x => Choice(x.ProjectId, x.ProjectName)).ToList();

    public async Task<List<ReportChoiceRow>> VendorsAsync()
        => (await context.Vendors.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.VendorId, x.Name }).ToListAsync()).Select(x => Choice(x.VendorId, x.Name)).ToList();

    public async Task<List<ReportChoiceRow>> ContractsAsync()
        => (await context.Contracts.AsNoTracking().Select(x => new { x.ContractId, x.ContractNo }).ToListAsync()).Select(x => Choice(x.ContractId, x.ContractNo)).ToList();

    public async Task<List<ReportChoiceRow>> RequisitionsAsync()
        => (await approval.GetRequisitionsForPoAsync()).Select(r => Choice(r.Id, $"{r.Number} - {r.Description}")).ToList();

    private Task RecordCreationAsync(int? userId, string? ip, int id)
        => userId.HasValue
            ? access.AuthorizeAsync(new AccessControlRequest { UserId = userId.Value, ResourceName = "PurchaseOrder", ActionName = "Create", ResourceId = id.ToString(CultureInfo.InvariantCulture), IpAddress = ip })
            : Task.CompletedTask;

    public async Task<(bool Success, string? Error)> CreateAsync(string poNumber, int projectId, int vendorId, int? contractId, string? description, decimal? value, int? userId, string? ip)
    {
        int id;
        try { id = await orders.CreateAsync(poNumber, projectId, vendorId, contractId, description, value); }
        catch (InvalidOperationException ex) { return (false, ex.Message); }   // a duplicate or empty number, an invalid amount: a readable refusal
        await RecordCreationAsync(userId, ip, id);   // the creator row of the separation-of-duties policy (Create and Approve)
        return (true, null);
    }

    public async Task<PoResult> CreateFromRequisitionAsync(int mrId, int vendorId, string currency, string? poNumber, PoActor actor, int? userId, string? ip)
    {
        var r = await approval.CreateFromRequisitionAsync(mrId, vendorId, currency, poNumber, actor);
        if (r.Success && r.Id.HasValue) await RecordCreationAsync(userId, ip, r.Id.Value);
        return r;
    }
}
