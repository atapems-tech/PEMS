using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PEMS.Application.Interfaces;
using PEMS.Application.Replenishment;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;
using PEMS.Web.Functions.Warehouse;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-471: pre-procurement intake. Real net-demand and replenishment stack (InMemory) with the procurement pipeline plugged in,
/// so "sent to procurement" is proven not to be recommended twice and to come back when the buyer dismisses it.
/// </summary>
public class PreProcurementServiceTests
{
    private sealed class Env
    {
        public required PEMSDbContext Db { get; init; }
        public required PreProcurementService Service { get; init; }
        public required ReplenishmentRecommendationService Replenishment { get; init; }
        public required FakeWorkflowRuntime Runtime { get; init; }
        public required FakePermissionService Perms { get; init; }
        public int Item, Wh, Project, Discipline;
    }

    private static readonly PreProcurementActor Buyer = new(30, new[] { "PRC.Buyer" }, "buyer");
    private static readonly ReplenishmentActor Warehouse = new(1, 1, new[] { "WH.Manager" });

    private static async Task<Env> NewAsync()
    {
        var db = new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>()
            .UseInMemoryDatabase("ppr_" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        var uom = new MaterialUOM { Code = "EA", Name = "Each" };
        var wh = new Warehouse { Code = "WH-1", Name = "Main" };
        var project = new Project { ProjectCode = "P-1", ProjectName = "Plant", IsActive = true };
        var discipline = new Discipline { Code = "ME", Name = "Mechanical", IsActive = true };
        db.AddRange(uom, wh, project, discipline);
        await db.SaveChangesAsync();
        var item = new MaterialItem { MaterialCode = "M-1", Description = "Bearing", UomId = uom.MaterialUOMId, IsStockItem = true };
        db.MaterialItems.Add(item);
        await db.SaveChangesAsync();
        db.MaterialStocks.Add(new MaterialStock { MaterialItemId = item.MaterialItemId, WarehouseId = wh.WarehouseId, OnHandQuantity = 3 });
        var sr = new StoreRequisition { RequisitionNumber = "SR-1", Status = "Approved", WarehouseId = wh.WarehouseId, RequestedById = 1 };
        sr.Lines.Add(new StoreRequisitionLine { MaterialItemId = item.MaterialItemId, RequestedQuantity = 8, ApprovedQuantity = 8 });   // shortage 5
        db.StoreRequisitions.Add(sr);
        await db.SaveChangesAsync();

        var perms = new FakePermissionService();
        var runtime = new FakeWorkflowRuntime();
        var service = new PreProcurementService(db, runtime, perms);
        var replenishment = new ReplenishmentRecommendationService(db,
            new NetDemandService(new NetDemandCollector(db), new UsableStockService(db), perms), perms, service);
        return new Env
        {
            Db = db, Service = service, Replenishment = replenishment, Runtime = runtime, Perms = perms,
            Item = item.MaterialItemId, Wh = wh.WarehouseId, Project = project.ProjectId, Discipline = discipline.DisciplineId
        };
    }

    private static async Task<ReplenishmentRunResult> RunAsync(Env e)
    {
        e.Db.ChangeTracker.Clear();
        var r = await e.Replenishment.RunAsync(new ReplenishmentRunRequest(), Warehouse);
        Assert.True(r.Success, r.Error);
        e.Db.ChangeTracker.Clear();
        return r;
    }

    private static async Task<int> OpenRecommendationAsync(Env e)
    {
        await RunAsync(e);
        return (await e.Db.ReplenishmentRecommendations.SingleAsync(r => r.Status == ReplenishmentStatuses.Open)).ReplenishmentRecommendationId;
    }

    private static async Task<int> SentDemandAsync(Env e)
    {
        var rec = await OpenRecommendationAsync(e);
        var r = await e.Service.SendRecommendationAsync(rec, Buyer);
        Assert.True(r.Success, r.Error);
        e.Db.ChangeTracker.Clear();
        return r.Id!.Value;
    }

    /// <summary>What the buyer's decision "add to a new requisition" of the model supply.demand leaves in the tables (PreProcurementDefinitionTests checks the action itself): a Draft
    /// requisition with one line of the demand, the demand Converted and linked to it.</summary>
    private static async Task<int> ConvertedAsync(Env e, int demandId)
    {
        var demand = await e.Db.ProcurementDemands.SingleAsync(d => d.ProcurementDemandId == demandId);
        var mr = new MaterialRequisition { MRNumber = "MR-100", ProjectId = e.Project, DisciplineId = e.Discipline, Description = demand.Description, Status = "Draft" };
        mr.Items.Add(new MaterialRequisitionItem { ItemDescription = demand.Description, MaterialItemId = demand.MaterialItemId, Quantity = (double)demand.Quantity, ProcurementDemandId = demandId });
        e.Db.MaterialRequisitions.Add(mr);
        await e.Db.SaveChangesAsync();
        demand.Status = ProcurementDemandStatuses.Converted;
        demand.MaterialRequisitionId = mr.MRId;
        await e.Db.SaveChangesAsync();
        return mr.MRId;
    }

    // ------------------------------------------------------------ recommendation -> queue

    [Fact]
    public async Task Sending_a_recommendation_raises_one_task_marks_it_Converted_and_keeps_its_history()
    {
        var e = await NewAsync();
        var recId = await OpenRecommendationAsync(e);

        var r = await e.Service.SendRecommendationAsync(recId, Buyer);

        Assert.True(r.Success, r.Error);
        var demand = await e.Db.ProcurementDemands.SingleAsync();
        Assert.Equal((ProcurementDemandSources.Replenishment, recId, e.Item, e.Wh, 5m, ProcurementDemandStatuses.Open),
            (demand.SourceType, demand.SourceId, demand.MaterialItemId, demand.WarehouseId, demand.Quantity, demand.Status));
        var rec = await e.Db.ReplenishmentRecommendations.Include(x => x.History).SingleAsync(x => x.ReplenishmentRecommendationId == recId);
        Assert.Equal(ReplenishmentStatuses.Converted, rec.Status);
        Assert.Contains(rec.History, h => h.Action == ReplenishmentHistoryActions.SentToProcurement && h.ToStatus == ReplenishmentStatuses.Converted);
        var instance = await e.Runtime.GetInstanceAsync(PreProcurementFlow.BusinessObjectType, demand.ProcurementDemandId);
        Assert.Equal("Running", instance!.Status);
        Assert.Single(e.Db.AuditLogs.Where(a => a.EntityName == nameof(ProcurementDemand) && a.Action == "Raise"));
    }

    [Fact]
    public async Task The_same_recommendation_cannot_be_sent_twice()
    {
        var e = await NewAsync();
        var recId = await OpenRecommendationAsync(e);
        Assert.True((await e.Service.SendRecommendationAsync(recId, Buyer)).Success);
        e.Db.ChangeTracker.Clear();

        var again = await e.Service.SendRecommendationAsync(recId, Buyer);

        Assert.False(again.Success);
        Assert.Single(e.Db.ProcurementDemands);
    }

    [Fact]
    public async Task Sending_needs_the_replenishment_edit_permission()
    {
        var e = await NewAsync();
        var recId = await OpenRecommendationAsync(e);
        e.Perms.AllowAll = false;

        Assert.Equal("Ppr_Err_Forbidden", (await e.Service.SendRecommendationAsync(recId, Buyer)).Error);
        Assert.Empty(e.Db.ProcurementDemands);
    }

    // ------------------------------------------------------------ planned supply: never recommended twice

    [Fact]
    public async Task While_procurement_has_the_shortage_the_next_run_does_not_recommend_it_again()
    {
        var e = await NewAsync();
        await SentDemandAsync(e);

        var run = await RunAsync(e);

        Assert.Equal(0, run.Created);
        Assert.DoesNotContain(e.Db.ReplenishmentRecommendations, r => r.Status == ReplenishmentStatuses.Open);
    }

    [Fact]
    public async Task A_dismissed_demand_lets_the_next_run_recommend_the_shortage_again()
    {
        var e = await NewAsync();
        var demandId = await SentDemandAsync(e);
        (await e.Db.ProcurementDemands.SingleAsync(d => d.ProcurementDemandId == demandId)).Status = ProcurementDemandStatuses.Dismissed;   // the buyer's decision "dismiss" of the model
        await e.Db.SaveChangesAsync();

        var run = await RunAsync(e);

        Assert.Equal(1, run.Created);
        Assert.Single(e.Db.ReplenishmentRecommendations, r => r.Status == ReplenishmentStatuses.Open);
    }

    [Fact]
    public async Task A_converted_demand_counts_until_its_MR_is_cancelled()
    {
        var e = await NewAsync();
        var demandId = await SentDemandAsync(e);
        var mrId = await ConvertedAsync(e, demandId);

        Assert.Equal(0, (await RunAsync(e)).Created);   // MR in Draft: still in procurement

        var mr = await e.Db.MaterialRequisitions.SingleAsync(m => m.MRId == mrId);
        mr.Status = "Cancelled";
        await e.Db.SaveChangesAsync();

        Assert.Equal(1, (await RunAsync(e)).Created);
    }

    [Theory]
    [InlineData(PurchaseOrderStatuses.Draft, 5)]
    [InlineData(PurchaseOrderStatuses.Approved, 5)]
    [InlineData(PurchaseOrderStatuses.Issued, 1)]
    [InlineData(PurchaseOrderStatuses.Closed, 1)]
    public async Task SCRUM473_Quantity_on_an_issued_PO_line_leaves_planned_supply(string poStatus, decimal expectedPlanned)
    {
        // once ordered on an issued PO, the quantity is incoming supply of the PO line; counting it here too would count it twice
        var e = await NewAsync();
        var demandId = await SentDemandAsync(e);
        var mrId = await ConvertedAsync(e, demandId);
        var mrItem = await e.Db.MaterialRequisitionItems.SingleAsync(i => i.MRId == mrId);
        var po = new PurchaseOrder { PoNumber = "PO-473", ProjectId = e.Project, VendorId = 1, Status = poStatus, IsActive = true };
        po.Lines.Add(new PurchaseOrderLine { LineNo = 1, MaterialRequisitionItemId = mrItem.MRItemId, MaterialItemId = e.Item, Description = "x", Quantity = 4 });
        e.Db.PurchaseOrders.Add(po);
        await e.Db.SaveChangesAsync();

        var planned = await e.Service.GetPlannedSupplyAsync(null);

        Assert.Equal(expectedPlanned, Assert.Single(planned).Value);
    }

    // ------------------------------------------------------------ work-order direct purchase

    [Fact]
    public async Task Direct_purchase_lines_of_a_released_work_order_are_raised_once()
    {
        var e = await NewAsync();
        var wo = new WorkOrder { WorkOrderNumber = "WO-9", EquipmentId = 1, Status = "Assigned" };
        e.Db.WorkOrders.Add(wo);
        await e.Db.SaveChangesAsync();
        e.Db.WorkOrderMaterials.AddRange(
            new WorkOrderMaterial { WorkOrderId = wo.WorkOrderId, MaterialItemId = e.Item, RequiredQuantity = 2, SupplyCode = WorkOrderMaterialSupplyCodes.DirectPurchase },
            new WorkOrderMaterial { WorkOrderId = wo.WorkOrderId, MaterialItemId = e.Item + 1000, RequiredQuantity = 4 });   // a stock line: not raised here
        await e.Db.SaveChangesAsync();
        e.Db.ChangeTracker.Clear();

        var first = await e.Service.RaiseDirectPurchaseLinesAsync(wo.WorkOrderId, Buyer);
        var second = await e.Service.RaiseDirectPurchaseLinesAsync(wo.WorkOrderId, Buyer);

        Assert.Equal(1, first.Count);
        Assert.Equal(0, second.Count);
        var d = await e.Db.ProcurementDemands.SingleAsync();
        Assert.Equal((ProcurementDemandSources.WorkOrderDirectPurchase, (int?)wo.WorkOrderId, 2m), (d.SourceType, d.WorkOrderId, d.Quantity));
    }

    [Fact]
    public async Task Direct_purchase_lines_of_an_unreleased_work_order_are_not_raised()
    {
        var e = await NewAsync();
        var wo = new WorkOrder { WorkOrderNumber = "WO-10", EquipmentId = 1, Status = "Open" };
        e.Db.WorkOrders.Add(wo);
        await e.Db.SaveChangesAsync();

        Assert.Equal("Whi_Err_NotReleased", (await e.Service.RaiseDirectPurchaseLinesAsync(wo.WorkOrderId, Buyer)).Error);
    }
}
