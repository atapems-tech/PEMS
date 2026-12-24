using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-471: pre-procurement intake. The planned supply of the replenishment run is checked by ReplenishmentShippedTests.
/// </summary>
public class PreProcurementServiceTests
{
    private sealed class Env
    {
        public required PEMSDbContext Db { get; init; }
        public required PreProcurementService Service { get; init; }
        public required FakeWorkflowRuntime Runtime { get; init; }
        public required FakePermissionService Perms { get; init; }
        public int Item, Wh, Project, Discipline;
    }

    private static readonly PreProcurementActor Buyer = new(30, new[] { "PRC.Buyer" }, "buyer");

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

        var perms = new FakePermissionService();
        var runtime = new FakeWorkflowRuntime();
        var service = new PreProcurementService(db, runtime, perms);
        return new Env
        {
            Db = db, Service = service, Runtime = runtime, Perms = perms,
            Item = item.MaterialItemId, Wh = wh.WarehouseId, Project = project.ProjectId, Discipline = discipline.DisciplineId
        };
    }

    /// <summary>An open recommendation as the shipped run leaves it (warehouse.replenishment): shortage 5.</summary>
    private static async Task<int> OpenRecommendationAsync(Env e)
    {
        var rec = new ReplenishmentRecommendation
        {
            MaterialItemId = e.Item, WarehouseId = e.Wh, UomId = (await e.Db.MaterialItems.AsNoTracking().SingleAsync()).UomId, Status = ReplenishmentStatuses.Open, Revision = 1, ShortageQuantity = 5, RecommendedQuantity = 5, IsCurrentlyDefinitive = true, InputFingerprint = "x",
        };
        e.Db.ReplenishmentRecommendations.Add(rec);
        await e.Db.SaveChangesAsync();
        e.Db.ChangeTracker.Clear();
        return rec.ReplenishmentRecommendationId;
    }

    private static async Task<int> SentDemandAsync(Env e)
    {
        var rec = await OpenRecommendationAsync(e);
        var r = await e.Service.SendRecommendationAsync(rec, Buyer);
        Assert.True(r.Success, r.Error);
        e.Db.ChangeTracker.Clear();
        return r.Id!.Value;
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
