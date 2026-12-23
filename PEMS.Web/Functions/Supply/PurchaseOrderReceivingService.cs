using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Application.Inventory;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Supply;

/// <summary>
/// SCRUM-473: the incoming supply of the net demand (<see cref="IIncomingSupplyProvider"/>): the open quantity of the stock lines of <b>issued</b> purchase orders at the line's delivery warehouse, plus
/// the quantity in QC at the warehouse of the receipt, by the one rule set <see cref="PoLineSupply"/>. Imported orders without lines carry no quantities and are left out (D8).
/// SCRUM-1350: receiving itself is on definitions (models warehouse.order-line and warehouse.irn-line, action po-release-inspection of core.po-line); this goes with the net demand (NetDemandService).
/// </summary>
public class PurchaseOrderReceivingService(PEMSDbContext _context) : IIncomingSupplyProvider
{
    // ================================================================== incoming supply (net demand)

    public async Task<IncomingSupplySnapshot> GetIncomingSupplyAsync(IReadOnlyCollection<int>? materialItemIds, CancellationToken ct = default)
    {
        var q = _context.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrder!.Status == PurchaseOrderStatuses.Issued
            && l.PurchaseOrder.IsActive && l.MaterialItemId != null && l.IsStockLine);
        if (materialItemIds is { Count: > 0 }) q = q.Where(l => materialItemIds.Contains(l.MaterialItemId!.Value));
        var lines = await q.Select(l => new
        {
            l.PurchaseOrderLineId, Item = l.MaterialItemId!.Value, l.WarehouseId, l.Quantity, l.Unit,
            UomCode = l.MaterialItem!.Uom != null ? l.MaterialItem.Uom.Code : null,
            UomName = l.MaterialItem.Uom != null ? l.MaterialItem.Uom.Name : null
        }).ToListAsync(ct);

        var quantities = new Dictionary<StockKey, decimal>();
        var keyIssues = new Dictionary<StockKey, List<NetDemandIssue>>();
        var itemIssues = new Dictionary<int, List<NetDemandIssue>>();
        if (lines.Count == 0) return IncomingSupplySnapshot.Empty;

        var receipts = await ReceiptsByLineAsync(lines.Select(l => l.PurchaseOrderLineId).ToList(), ct);

        void Add(StockKey key, decimal qty)
        {
            if (qty <= 0m) return;
            quantities[key] = quantities.GetValueOrDefault(key) + qty;
        }

        foreach (var l in lines)
        {
            if (!SameUnit(l.Unit, l.UomCode, l.UomName))
            {
                var issue = new NetDemandIssue(NetDemandIssueCode.IncomingUnitIncompatible, $"PO line {l.PurchaseOrderLineId}: unit '{l.Unit}'");
                if (l.WarehouseId.HasValue) Push(keyIssues, new StockKey(l.Item, l.WarehouseId.Value), issue);
                else Push(itemIssues, l.Item, issue);
                continue;
            }

            var lineReceipts = receipts.GetValueOrDefault(l.PurchaseOrderLineId) ?? new List<PoLineReceipt>();
            var b = PoLineSupply.Compute(l.Quantity, lineReceipts);

            if (b.Outstanding > 0m)
            {
                if (l.WarehouseId.HasValue) Add(new StockKey(l.Item, l.WarehouseId.Value), b.Outstanding);
                else Push(itemIssues, l.Item, new NetDemandIssue(NetDemandIssueCode.IncomingWarehouseUnknown, $"PO line {l.PurchaseOrderLineId}"));
            }

            // D6a: in QC counts as incoming at the warehouse where it was received
            foreach (var r in lineReceipts.Where(r => PoLineSupply.IsInQc(r.IrnStatus)))
                Add(new StockKey(l.Item, r.WarehouseId), r.Received);
        }

        return new IncomingSupplySnapshot(quantities,
            keyIssues.ToDictionary(k => k.Key, k => (IReadOnlyList<NetDemandIssue>)k.Value),
            itemIssues.ToDictionary(k => k.Key, k => (IReadOnlyList<NetDemandIssue>)k.Value));
    }

    // ================================================================== helpers

    private static void Push<TKey>(Dictionary<TKey, List<NetDemandIssue>> map, TKey key, NetDemandIssue issue) where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new List<NetDemandIssue>();
        list.Add(issue);
    }

    /// <summary>A PO line without a unit is in the material's unit; otherwise the text must name that unit (no conversion, D5).</summary>
    internal static bool SameUnit(string? lineUnit, string? uomCode, string? uomName)
    {
        if (string.IsNullOrWhiteSpace(lineUnit)) return true;
        var u = lineUnit.Trim();
        return (uomCode != null && string.Equals(u, uomCode.Trim(), StringComparison.OrdinalIgnoreCase))
               || (uomName != null && string.Equals(u, uomName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private async Task<Dictionary<int, List<PoLineReceipt>>> ReceiptsByLineAsync(IReadOnlyCollection<int> poLineIds, CancellationToken ct)
    {
        if (poLineIds.Count == 0) return new Dictionary<int, List<PoLineReceipt>>();
        var rows = await _context.IrnReceiptLines.AsNoTracking()
            .Where(l => l.PurchaseOrderLineId != null && poLineIds.Contains(l.PurchaseOrderLineId.Value) && l.IsActive && l.IrnReceipt!.IsActive).Select(l => new
        {
            LineId = l.PurchaseOrderLineId!.Value, l.IrnReceipt!.Status, l.IrnReceipt.WarehouseId, l.ReceivedQuantity, l.AcceptedQuantity,
            l.RejectedQuantity, l.HoldQuantity, l.HoldAcceptedQuantity, l.HoldRejectedQuantity, Resolved = l.HoldResolvedAt != null, l.RejectionAction
        }).ToListAsync(ct);

        return rows.GroupBy(r => r.LineId).ToDictionary(g => g.Key, g => g.Select(r => new PoLineReceipt(r.Status, r.WarehouseId, r.ReceivedQuantity,
            r.AcceptedQuantity, r.RejectedQuantity, r.HoldQuantity, r.HoldAcceptedQuantity, r.HoldRejectedQuantity, r.Resolved, r.RejectionAction)).ToList());
    }
}
