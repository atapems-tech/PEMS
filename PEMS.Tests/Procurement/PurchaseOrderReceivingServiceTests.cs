using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Application.Inventory;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Workflow;
using PEMS.Persistence.Services;
using PEMS.Web.Functions.Warehouse;
using PEMS.Web.Functions.Supply;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-473: the incoming supply of the net demand from purchase order lines and receipts (D6a, D6b, D8). Receiving itself is on definitions: ReceivingShippedTests.
/// </summary>
public class PurchaseOrderReceivingServiceTests
{
    private sealed class Env
    {
        public required PEMSDbContext Db { get; init; }
        public required PurchaseOrderReceivingService Service { get; init; }
        public int Po, Line1, Line2, FreeLine, Item1, Item2;
    }

    private const int Vendor = 1, OtherVendor = 2, Wh = 1, Wh2 = 2;

    private static async Task<Env> NewAsync(string poStatus = PurchaseOrderStatuses.Issued, string? line1Unit = null, int? line1Wh = Wh, bool requiresInspection = false)
    {
        var db = PemsDbContextFactory.CreateInMemory("rcv_" + Guid.NewGuid().ToString("N"));
        db.Vendors.AddRange(new Vendor { VendorId = Vendor, Name = "Acme", IsActive = true }, new Vendor { VendorId = OtherVendor, Name = "Other", IsActive = true });
        db.Warehouses.AddRange(new Warehouse { WarehouseId = Wh, Code = "WH-01", Name = "Main", IsActive = true },
            new Warehouse { WarehouseId = Wh2, Code = "WH-02", Name = "Site", IsActive = true });
        db.Departments.Add(new Department { DepartmentId = 1, Name = "Warehouse" });
        db.Employees.Add(new Employee { EmployeeId = 1, FirstName = "Receiving", LastName = "Clerk", DepartmentId = 1, IsActive = true });
        var uom = new MaterialUOM { Code = "EA", Name = "Each", IsActive = true };
        db.Add(uom);
        var project = new Project { ProjectCode = "P-1", ProjectName = "Plant", IsActive = true };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        var item1 = new MaterialItem { MaterialCode = "M-1", Description = "Bearing", IsActive = true, IsStockItem = true, UomId = uom.MaterialUOMId };
        var item2 = new MaterialItem { MaterialCode = "M-2", Description = "Seal", IsActive = true, IsStockItem = true, UomId = uom.MaterialUOMId };
        db.MaterialItems.AddRange(item1, item2);
        var package = new ProcurementPackage { PackageNumber = "PP-1", ProjectId = project.ProjectId, Title = "Pumps", IsActive = true, RequiresInspection = requiresInspection };
        db.ProcurementPackages.Add(package);
        await db.SaveChangesAsync();
        var tender = new Tender { ProcurementPackageId = package.ProcurementPackageId, IsActive = true };
        db.Tenders.Add(tender);
        await db.SaveChangesAsync();

        var po = new PurchaseOrder { PoNumber = "PO-1", ProjectId = project.ProjectId, VendorId = Vendor, Currency = "IRR", Status = poStatus, IsActive = true };
        po.Lines.Add(new PurchaseOrderLine { LineNo = 1, MaterialItemId = item1.MaterialItemId, Description = "Bearing", Quantity = 20, Unit = line1Unit, WarehouseId = line1Wh, IsStockLine = true, TenderId = tender.TenderId });
        po.Lines.Add(new PurchaseOrderLine { LineNo = 2, MaterialItemId = item2.MaterialItemId, Description = "Seal", Quantity = 5, Unit = "EA", WarehouseId = Wh, IsStockLine = true });
        po.Lines.Add(new PurchaseOrderLine { LineNo = 3, Description = "Alignment service", Quantity = 1, IsStockLine = false });
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var lines = po.Lines.OrderBy(l => l.LineNo).ToList();
        return new Env
        {
            Db = db, Service = new PurchaseOrderReceivingService(db),
            Po = po.PoId, Line1 = lines[0].PurchaseOrderLineId, Line2 = lines[1].PurchaseOrderLineId, FreeLine = lines[2].PurchaseOrderLineId,
            Item1 = item1.MaterialItemId, Item2 = item2.MaterialItemId
        };
    }

    private static async Task<int> DraftIrnAsync(Env e, int vendor = Vendor, int wh = Wh)
    {
        var irn = new IrnReceipt { IrnNumber = "IRN-" + Guid.NewGuid().ToString("N")[..6], Status = "Draft", VendorId = vendor, WarehouseId = wh, ReceivedById = 1, PurchaseOrderId = e.Po, IsActive = true };
        e.Db.IrnReceipts.Add(irn);
        await e.Db.SaveChangesAsync();
        e.Db.ChangeTracker.Clear();
        return irn.IrnReceiptId;
    }

    private static async Task<int> ReceiveAndSubmitAsync(Env e, decimal qty1, decimal qty2 = 0, int wh = Wh)
    {
        var irnId = await DraftIrnAsync(e, wh: wh);
        e.Db.IrnReceiptLines.Add(new IrnReceiptLine { IrnReceiptId = irnId, PurchaseOrderLineId = e.Line1, MaterialItemId = e.Item1, ReceivedQuantity = qty1, IsActive = true });
        if (qty2 > 0) e.Db.IrnReceiptLines.Add(new IrnReceiptLine { IrnReceiptId = irnId, PurchaseOrderLineId = e.Line2, MaterialItemId = e.Item2, ReceivedQuantity = qty2, IsActive = true });
        // the state the step submit of the flow warehouse.irn leaves
        (await e.Db.IrnReceipts.SingleAsync(r => r.IrnReceiptId == irnId)).Status = "Submitted";
        await e.Db.SaveChangesAsync();
        e.Db.ChangeTracker.Clear();
        return irnId;
    }

    /// <summary>The state the steps disposition and approve of the flow warehouse.irn leave: the first line split as given, the others accepted in full, the IRN Closed (the stock posting is the flow's, not read here).</summary>
    private static async Task<int> DispositionAsync(Env e, int irnId, decimal accepted, decimal rejected, decimal hold)
    {
        var lines = await e.Db.IrnReceiptLines.Where(l => l.IrnReceiptId == irnId).OrderBy(l => l.IrnReceiptLineId).ToListAsync();
        for (var i = 0; i < lines.Count; i++)
        {
            lines[i].AcceptedQuantity = i == 0 ? accepted : lines[i].ReceivedQuantity;
            lines[i].RejectedQuantity = i == 0 ? rejected : 0m;
            lines[i].HoldQuantity = i == 0 ? hold : 0m;
        }
        (await e.Db.IrnReceipts.SingleAsync(r => r.IrnReceiptId == irnId)).Status = "Closed";
        await e.Db.SaveChangesAsync();
        e.Db.ChangeTracker.Clear();
        return lines[0].IrnReceiptLineId;
    }

    [Fact]
    public async Task IncomingSupply_IsOpenQuantityAtTheDeliveryWarehouse_PlusInQcAtTheReceivingWarehouse()
    {
        var e = await NewAsync();
        var before = await e.Service.GetIncomingSupplyAsync(null);
        Assert.Equal(20, before.QuantityFor(new StockKey(e.Item1, Wh)));
        Assert.Equal(5, before.QuantityFor(new StockKey(e.Item2, Wh)));

        await ReceiveAndSubmitAsync(e, 12, wh: Wh2);   // in QC at WH-02

        var after = await e.Service.GetIncomingSupplyAsync(new[] { e.Item1 });
        Assert.Equal(8, after.QuantityFor(new StockKey(e.Item1, Wh)));
        Assert.Equal(12, after.QuantityFor(new StockKey(e.Item1, Wh2)));
        Assert.Equal(0, after.QuantityFor(new StockKey(e.Item2, Wh)));   // filtered out
    }

    [Fact]
    public async Task IncomingSupply_AfterApproval_AcceptedAndHoldAreNotIncoming_RejectedReopens()
    {
        var e = await NewAsync();
        var irnId = await ReceiveAndSubmitAsync(e, 12);
        await DispositionAsync(e, irnId, accepted: 9, rejected: 1, hold: 2);

        var s = await e.Service.GetIncomingSupplyAsync(null);

        Assert.Equal(9, s.QuantityFor(new StockKey(e.Item1, Wh)));   // 8 open + 1 reopened (replace is the default)
    }

    [Theory]
    [InlineData(PurchaseOrderStatuses.Draft)]
    [InlineData(PurchaseOrderStatuses.Approved)]
    [InlineData(PurchaseOrderStatuses.Closed)]
    [InlineData(PurchaseOrderStatuses.Cancelled)]
    public async Task IncomingSupply_CountsOnlyIssuedPos(string status)
    {
        var e = await NewAsync(status);
        Assert.Empty((await e.Service.GetIncomingSupplyAsync(null)).Quantities);
    }

    [Fact]
    public async Task ImportedPoWithoutLines_IsLeftOut_D8()
    {
        var e = await NewAsync(PurchaseOrderStatuses.Cancelled);
        e.Db.PurchaseOrders.Add(new PurchaseOrder { PoNumber = "IMP-1", ProjectId = 1, VendorId = Vendor, Status = PurchaseOrderStatuses.Issued, Value = 1000, IsActive = true });
        await e.Db.SaveChangesAsync();

        var s = await e.Service.GetIncomingSupplyAsync(null);
        Assert.Empty(s.Quantities);
        Assert.Empty(s.Issues);
    }

    [Fact]
    public async Task OtherUnit_IsNotCounted_AndBlocksTheResult()
    {
        var e = await NewAsync(line1Unit: "BOX");
        var s = await e.Service.GetIncomingSupplyAsync(null);

        Assert.Equal(0, s.QuantityFor(new StockKey(e.Item1, Wh)));
        var issue = Assert.Single(s.IssuesFor(new StockKey(e.Item1, Wh)));
        Assert.Equal(NetDemandIssueCode.IncomingUnitIncompatible, issue.Code);
        Assert.True(issue.IsBlocking);
    }

    [Fact]
    public async Task OpenStockLineWithoutWarehouse_IsReportedForEveryWarehouseOfTheItem()
    {
        var e = await NewAsync(line1Wh: null);
        var s = await e.Service.GetIncomingSupplyAsync(null);

        Assert.Contains(s.IssuesFor(new StockKey(e.Item1, Wh2)), i => i.Code == NetDemandIssueCode.IncomingWarehouseUnknown);
        Assert.Equal(0, s.QuantityFor(new StockKey(e.Item1, Wh)));
    }

    // ================================================================== D6b rejection decision

    [Fact]
    public async Task CloseShort_RemovesTheRejectedQuantityFromIncoming()
    {
        var e = await NewAsync();
        var irnId = await ReceiveAndSubmitAsync(e, 12);
        var lineId = await DispositionAsync(e, irnId, accepted: 9, rejected: 3, hold: 0);
        Assert.Equal(11, (await e.Service.GetIncomingSupplyAsync(null)).QuantityFor(new StockKey(e.Item1, Wh)));

        (await e.Db.IrnReceiptLines.SingleAsync(l => l.IrnReceiptLineId == lineId)).RejectionAction = IrnRejectionActions.CloseShort;   // what the action irn-decide-rejection writes
        await e.Db.SaveChangesAsync();

        Assert.Equal(8, (await e.Service.GetIncomingSupplyAsync(null)).QuantityFor(new StockKey(e.Item1, Wh)));
    }
}
