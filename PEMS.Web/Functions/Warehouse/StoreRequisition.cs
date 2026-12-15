using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Warehouse;

/// <summary>One store requisition of the list.</summary>
public sealed record StoreRequisitionRow(int StoreRequisitionId, string RequisitionNumber, string Status, string Warehouse, string RequestedBy, DateTime RequestedDate, string Purpose);

/// <summary>The head of one store requisition (one row); NextStatus is where the Advance command moves it (empty at the end).</summary>
public sealed record StoreRequisitionDetailRow(int StoreRequisitionId, string RequisitionNumber, string Status, string NextStatus, string Warehouse, string RequestedBy, string ApprovedBy, string WorkOrder, DateTime RequestedDate, string Purpose);

/// <summary>One line: what was asked, approved, issued and what remains of the approved quantity.</summary>
public sealed record StoreRequisitionLineRow(int StoreRequisitionLineId, string Material, decimal Requested, decimal? Approved, decimal Issued, decimal Remaining);

public sealed record StoreRequisitionHistoryRow(int Id, DateTime Date, string From, string To, string By, string Reason);

/// <summary>
/// SCRUM-1331 (W3-S): in the named-function home of the module warehouse: the operations of the area StoreRequisition, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-664: what StoreRequisitionController read and did, as operations; the lifecycle service keeps every rule.
/// Contract: The store requisition (internal stock request: Draft, Submitted, Approved, Reserved, Issued, Closed) as operations (SCRUM-664). The reads are what StoreRequisitionController queried; the commands call
/// IStoreRequisitionLifecycleService, which keeps the permission, identity, separation-of-duties and transition rules. The old per-line quantity forms became per-line commands.
/// </summary>
public sealed class StoreRequisitionFunctions(PEMSDbContext context, IStoreRequisitionLifecycleService lifecycle, INumberingService numbering)
{
    private const int ListLimit = 2000;

    private static readonly Dictionary<string, string> NextStatusMap = new()
    {
        ["Draft"] = "Submitted", ["Submitted"] = "Approved", ["Approved"] = "Reserved", ["Reserved"] = "Issued", ["PartiallyIssued"] = "Issued", ["Issued"] = "Closed",
    };

    [PEMS.Application.Common.PemsOperation("StoreRequisition", "List", "StoreRequisition.View")]
    public async Task<List<StoreRequisitionRow>> ListAsync(string? status = null)
    {
        var query = context.StoreRequisitions.AsNoTracking().Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var rows = await query.OrderByDescending(x => x.RequestedDate).ThenByDescending(x => x.StoreRequisitionId).Take(ListLimit)
            .Select(x => new { x.StoreRequisitionId, x.RequisitionNumber, x.Status, Warehouse = x.Warehouse!.Code, By = x.RequestedBy!.FirstName + " " + x.RequestedBy!.LastName, x.RequestedDate, x.Purpose }).ToListAsync();
        return rows.Select(x => new StoreRequisitionRow(x.StoreRequisitionId, x.RequisitionNumber, x.Status, x.Warehouse, x.By, x.RequestedDate, x.Purpose ?? "")).ToList();
    }

    [PEMS.Application.Common.PemsOperation("StoreRequisition", "Detail", "StoreRequisition.View")]
    public async Task<List<StoreRequisitionDetailRow>> DetailAsync(int id)
    {
        var r = await context.StoreRequisitions.AsNoTracking().Include(x => x.Warehouse).Include(x => x.RequestedBy).Include(x => x.ApprovedBy).Include(x => x.WorkOrder).FirstOrDefaultAsync(x => x.StoreRequisitionId == id);
        if (r is null) return [];
        return [new StoreRequisitionDetailRow(r.StoreRequisitionId, r.RequisitionNumber, r.Status, NextStatusMap.GetValueOrDefault(r.Status, ""), r.Warehouse?.Code ?? "", $"{r.RequestedBy?.FirstName} {r.RequestedBy?.LastName}".Trim(),
            r.ApprovedBy is null ? "" : $"{r.ApprovedBy.FirstName} {r.ApprovedBy.LastName}".Trim(), r.WorkOrder?.WorkOrderNumber ?? "", r.RequestedDate, r.Purpose ?? "")];
    }

    [PEMS.Application.Common.PemsOperation("StoreRequisition", "Lines", "StoreRequisition.View")]
    public async Task<List<StoreRequisitionLineRow>> LinesAsync(int id)
    {
        var lines = await context.StoreRequisitionLines.AsNoTracking().Include(x => x.MaterialItem).Where(x => x.StoreRequisitionId == id && x.IsActive).OrderBy(x => x.StoreRequisitionLineId).ToListAsync();
        return lines.Select(l =>
        {
            var approved = l.ApprovedQuantity ?? l.RequestedQuantity;
            return new StoreRequisitionLineRow(l.StoreRequisitionLineId, $"{l.MaterialItem?.MaterialCode} - {l.MaterialItem?.Description}", l.RequestedQuantity, l.ApprovedQuantity, l.IssuedQuantity, Math.Max(0m, approved - l.IssuedQuantity));
        }).ToList();
    }

    [PEMS.Application.Common.PemsOperation("StoreRequisition", "History", "StoreRequisition.View")]
    public async Task<List<StoreRequisitionHistoryRow>> HistoryAsync(int id)
        => (await context.StoreRequisitionStatusHistories.AsNoTracking().Include(x => x.ChangedBy).Where(x => x.StoreRequisitionId == id).OrderByDescending(x => x.ChangedDate).ToListAsync())
            .Select(h => new StoreRequisitionHistoryRow(h.StoreRequisitionStatusHistoryId, h.ChangedDate, h.FromStatus, h.ToStatus, h.ChangedBy is null ? "" : $"{h.ChangedBy.FirstName} {h.ChangedBy.LastName}".Trim(), h.Reason ?? "")).ToList();

    /// <summary>A new Draft requisition for the signed-in employee, numbered by the numbering service.</summary>
    [PEMS.Application.Common.PemsOperation("StoreRequisition", "Create", "StoreRequisition.Create")]
    public async Task<(bool Success, string? Error)> CreateAsync(int warehouseId, string? purpose, int? workOrderId, StoreRequisitionActor actor)
    {
        if (!actor.EmployeeId.HasValue) return (false, "The employee linked to this user was not found.");
        var requisition = new StoreRequisition
        {
            RequisitionNumber = await numbering.GetNextNumberAsync("StoreRequisition"), Status = "Draft", WarehouseId = warehouseId, WorkOrderId = workOrderId, RequestedById = actor.EmployeeId.Value,
            RequestedDate = DateTime.Now, Purpose = purpose, IsActive = true, CreatedDate = DateTime.Now
        };
        await context.StoreRequisitions.AddAsync(requisition);
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("StoreRequisition", "AddLine", "StoreRequisition.Create")]
    public async Task<(bool Success, string? Error)> AddLineAsync(int storeRequisitionId, int materialItemId, decimal requestedQuantity)
    {
        var requisition = await context.StoreRequisitions.FirstOrDefaultAsync(x => x.StoreRequisitionId == storeRequisitionId);
        if (requisition is null) return (false, "Store requisition not found.");
        if (requisition.Status != "Draft") return (false, "A line can only be added while the requisition is a Draft.");
        if (requestedQuantity <= 0) return (false, "The requested quantity must be greater than zero.");
        await context.StoreRequisitionLines.AddAsync(new StoreRequisitionLine { StoreRequisitionId = storeRequisitionId, MaterialItemId = materialItemId, RequestedQuantity = requestedQuantity, IsActive = true, CreatedDate = DateTime.Now });
        await context.SaveChangesAsync();
        return (true, null);
    }

    /// <summary>Moves the requisition to the next status of its flow (Submitted, Approved, Reserved, Issued, Closed).</summary>
    [PEMS.Application.Common.PemsOperation("StoreRequisition", "Advance", "StoreRequisition.View")]
    public async Task<(bool Success, string? Error)> AdvanceAsync(int id, string? reason, string? requestKey, StoreRequisitionActor actor)
    {
        var status = await context.StoreRequisitions.AsNoTracking().Where(x => x.StoreRequisitionId == id).Select(x => x.Status).FirstOrDefaultAsync();
        if (status is null) return (false, "Store requisition not found.");
        if (!NextStatusMap.TryGetValue(status, out var next)) return (false, "This requisition is in its final status.");
        return await lifecycle.AdvanceStatusAsync(id, next, reason, actor, requestKey);
    }

    [PEMS.Application.Common.PemsOperation("StoreRequisition", "Reject", "StoreRequisition.View")]
    public Task<(bool Success, string? Error)> RejectAsync(int id, string? reason, StoreRequisitionActor actor) => lifecycle.AdvanceStatusAsync(id, "Rejected", reason, actor);

    [PEMS.Application.Common.PemsOperation("StoreRequisition", "Cancel", "StoreRequisition.View")]
    public Task<(bool Success, string? Error)> CancelAsync(int id, string? reason, StoreRequisitionActor actor) => lifecycle.AdvanceStatusAsync(id, "Cancelled", reason, actor);

    /// <summary>Closes with a shortage after a partial issue: the rest of the reservation is released.</summary>
    [PEMS.Application.Common.PemsOperation("StoreRequisition", "CloseShort", "StoreRequisition.View")]
    public Task<(bool Success, string? Error)> CloseShortAsync(int id, string? reason, StoreRequisitionActor actor) => lifecycle.AdvanceStatusAsync(id, "Closed", reason, actor);

    /// <summary>Sets the approved quantity of one line (Submitted only, Approve permission; the service checks).</summary>
    [PEMS.Application.Common.PemsOperation("StoreRequisition", "SetApprovedQuantity", "StoreRequisition.View")]
    public Task<(bool Success, string? Error)> SetApprovedQuantityAsync(int id, int lineId, decimal approved, string? requestKey, StoreRequisitionActor actor)
        => lifecycle.SetApprovedQuantitiesAsync(id, new Dictionary<int, decimal> { [lineId] = approved }, actor, requestKey);

    /// <summary>Issues the whole remaining reservation of every line.</summary>
    [PEMS.Application.Common.PemsOperation("StoreRequisition", "IssueAll", "StoreRequisition.View")]
    public Task<(bool Success, string? Error)> IssueAllAsync(int id, string? reason, string? requestKey, StoreRequisitionActor actor)
        => lifecycle.IssueAsync(id, null, reason, actor, requestKey);

    /// <summary>Issues a quantity of one line (a partial issue leaves the requisition PartiallyIssued).</summary>
    [PEMS.Application.Common.PemsOperation("StoreRequisition", "IssueLine", "StoreRequisition.View")]
    public Task<(bool Success, string? Error)> IssueLineAsync(int id, int lineId, decimal quantity, string? reason, string? requestKey, StoreRequisitionActor actor)
        => lifecycle.IssueAsync(id, new Dictionary<int, decimal> { [lineId] = quantity }, reason, actor, requestKey);
}
