namespace PEMS.Application.Interfaces;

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

/// <summary>One line with what was received against it.</summary>
public sealed record PurchaseOrderReceivingRow(int PurchaseOrderLineId, int LineNo, string Description, string Material, string Warehouse, decimal Ordered, decimal Received, decimal InQc, decimal Accepted, decimal OnHold,
    decimal Outstanding, decimal OverReceived, bool InspectionRequired, DateTime? InspectionReleasedAt, string InspectionPlan)
{
    /// <summary>SCRUM-947: the baseline receiving table showed whether a line waits for its inspection release, and refused receipt of a line without a catalogued material.</summary>
    public bool InspectionPending => InspectionRequired && InspectionReleasedAt is null;
    public bool InspectionReleased => InspectionRequired && InspectionReleasedAt is not null;
    public bool CanReceive => !string.IsNullOrEmpty(Material);
    public bool NotCatalogued => !CanReceive;
}

/// <summary>
/// The purchase order (SCRUM-741) as operations: the reads are what PurchaseOrderController showed (list, head with the approval route, lines, receiving) and the lookups of its forms; the create commands keep the
/// access-control record behind the separation-of-duties rule (the creator may not approve or issue); the line, submit, route, approve, reject and inspection-release commands are the operations marked on
/// IPurchaseOrderApprovalService and IPurchaseOrderReceivingService; issue is marked on IPurchaseOrderService and runs under the strict access guard.
/// </summary>
public interface IPurchaseOrderOperations
{
    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "List", "PurchaseOrder.View")]
    Task<List<PurchaseOrderRow>> ListAsync();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Detail", "PurchaseOrder.View")]
    Task<List<PurchaseOrderDetailRow>> DetailAsync(int id, List<string>? userRoles = null, string? userName = null);

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Lines", "PurchaseOrder.View")]
    Task<List<PurchaseOrderLineRow>> LinesAsync(int id);

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Receiving", "PurchaseOrder.View")]
    Task<List<PurchaseOrderReceivingRow>> ReceivingAsync(int id);

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Projects", "PurchaseOrder.Create")]
    Task<List<ReportChoiceRow>> ProjectsAsync();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Vendors", "PurchaseOrder.Create")]
    Task<List<ReportChoiceRow>> VendorsAsync();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Contracts", "PurchaseOrder.Create")]
    Task<List<ReportChoiceRow>> ContractsAsync();

    /// <summary>The requisitions that may feed a purchase order.</summary>
    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Requisitions", "PurchaseOrder.View")]
    Task<List<ReportChoiceRow>> RequisitionsAsync();

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "Create", "PurchaseOrder.Create")]
    Task<(bool Success, string? Error)> CreateAsync(string poNumber, int projectId, int vendorId, int? contractId, string? description, decimal? value, int? userId, string? ip);

    [PEMS.Application.Common.PemsOperation("PurchaseOrder", "CreateFromRequisition", "PurchaseOrder.Create")]
    Task<PoResult> CreateFromRequisitionAsync(int mrId, int vendorId, string currency, string? poNumber, PoActor actor, int? userId, string? ip);
}
