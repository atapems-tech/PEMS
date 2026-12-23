using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Warehouse;

/// <summary>One line of the OS&amp;D report (over, short and damaged) of an IRN.</summary>
public sealed record IrnOsdRow(int IrnReceiptLineId, int? PoLineNo, string Material, decimal Ordered, decimal ReceivedBefore, decimal ThisReceipt, decimal Over, decimal Short, decimal? Accepted, decimal Rejected, decimal Hold, string Action, string Notes);

/// <summary>
/// SCRUM-1250 (ERP round 1): the receipt itself is on definitions: list, head, lines, history, disposition records, create and add line are sources and actions of the models warehouse.irn,
/// warehouse.irn-line, warehouse.irn-history and warehouse.irn-disposition; submit, cancel, the disposition, the QA decision (it posts the accepted quantity to stock) and the hold resolution
/// are steps of the flow warehouse.irn. What stays here are the three operations that read or write through the receiving service of the purchase order (order lines, OS&amp;D, receive against a line).
/// </summary>
public sealed class IrnReceiptFunctions(PEMSDbContext context, IPurchaseOrderReceivingService receiving)
{
    /// <summary>The lines of the order the receipt is raised against, with what is received and still open.</summary>
    [PEMS.Application.Common.PemsOperation("Irn", "PoLines", "IRN.View")]
    public async Task<List<PurchaseOrderReceivingRow>> PoLinesAsync(int id)
    {
        var poId = await context.IrnReceipts.AsNoTracking().Where(x => x.IrnReceiptId == id).Select(x => x.PurchaseOrderId).FirstOrDefaultAsync();
        if (!poId.HasValue) return [];
        return (await receiving.GetPoLinesAsync(poId.Value)).Select(l => new PurchaseOrderReceivingRow(l.PurchaseOrderLineId, l.LineNo, l.Description, l.MaterialCode ?? "", l.WarehouseCode ?? "", l.Ordered, l.Received, l.InQc, l.Accepted, l.OnHold,
            l.Outstanding, l.OverReceived, l.InspectionRequired, l.InspectionReleasedAt, l.InspectionTestPlanNumber ?? "")).ToList();
    }

    [PEMS.Application.Common.PemsOperation("Irn", "Osd", "IRN.View")]
    public async Task<List<IrnOsdRow>> OsdAsync(int id)
        => (await receiving.GetOsdReportAsync(id))?.Lines.Select(l => new IrnOsdRow(l.IrnReceiptLineId, l.PoLineNo, l.MaterialCode, l.Ordered, l.ReceivedBefore, l.ThisReceipt, l.Over, l.Short, l.Accepted, l.Rejected, l.Hold, l.RejectionAction ?? "", l.Notes ?? "")).ToList() ?? [];

    /// <summary>Receives a quantity against one line of the order the receipt is raised against.</summary>
    [PEMS.Application.Common.PemsOperation("Irn", "ReceiveFromPo", "IRN.Create")]
    public Task<PoReceivingResult> ReceiveFromPoAsync(int id, int purchaseOrderLineId, decimal quantity, PoReceivingActor actor)
        => receiving.ReceiveAgainstPoAsync(id, [new IrnPoLineInput(purchaseOrderLineId, quantity)], actor);
}
