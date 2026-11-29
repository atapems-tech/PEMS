using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using Xunit;

namespace PEMS.Tests.Cmms;

public class ProductionPlanningServiceTests
{
    private static PEMSDbContext NewDb()
    {
        var opts = new DbContextOptionsBuilder<PEMSDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        return new PEMSDbContext(opts);
    }

    [Fact]
    public async Task WorkCenterLoad_detects_overloaded_work_center()
    {
        await using var db = NewDb();
        var fl = new FunctionalLocation { Code = "FL-1", Name = "Plant 1" };
        db.FunctionalLocations.Add(fl);
        await db.SaveChangesAsync();

        var wc = new ProductionWorkCenter { Code = "WC-01", Name = "Line 1", FunctionalLocationId = fl.FunctionalLocationId, IsActive = true };
        var mat = new MaterialItem { MaterialCode = "FG-100", Description = "Finished Product", IsActive = true };
        db.ProductionWorkCenters.Add(wc);
        db.MaterialItems.Add(mat);
        await db.SaveChangesAsync();

        var day = new DateTime(2026, 12, 1);
        db.ProductionOrders.AddRange(
            new ProductionOrder { OrderNumber = "PO-1", MaterialItemId = mat.MaterialItemId, ProductionWorkCenterId = wc.ProductionWorkCenterId, PlannedQuantity = 100, Status = "Released", PlannedStartDate = day, PlannedFinishDate = day.AddDays(1) },
            new ProductionOrder { OrderNumber = "PO-2", MaterialItemId = mat.MaterialItemId, ProductionWorkCenterId = wc.ProductionWorkCenterId, PlannedQuantity = 50, Status = "Planned", PlannedStartDate = day, PlannedFinishDate = day.AddDays(1) }
        );
        await db.SaveChangesAsync();

        var recipeSvc = new ProductionRecipeService(db);
        var svc = new ProductionPlanningService(db, recipeSvc);

        var loads = await svc.GetWorkCenterLoadAsync(day, day.AddDays(1), hoursPerDay: 8m);
        var row = Assert.Single(loads);
        Assert.Equal("WC-01", row.WorkCenterCode);
        Assert.Equal(2, row.ScheduledOrderCount);
        Assert.Equal(32m, row.ScheduledHours);
        Assert.Equal(16m, row.AvailableHours);
        Assert.Equal(200m, row.UtilizationPercent);
        Assert.Equal("Overloaded", row.LoadStatus);
    }

    [Fact]
    public async Task CheckOrderMaterialShortage_reports_soft_shortage_against_available_stock()
    {
        await using var db = NewDb();
        var fl = new FunctionalLocation { Code = "FL-2", Name = "Plant 2" };
        var wh = new Warehouse { Code = "WH-1", Name = "Main WH", IsActive = true };
        db.FunctionalLocations.Add(fl);
        db.Warehouses.Add(wh);
        await db.SaveChangesAsync();

        var wc = new ProductionWorkCenter { Code = "WC-02", Name = "Line 2", FunctionalLocationId = fl.FunctionalLocationId, IsActive = true };
        var fg = new MaterialItem { MaterialCode = "FG-200", Description = "Product 200", IsActive = true };
        var rm = new MaterialItem { MaterialCode = "RM-01", Description = "Resin", IsActive = true };
        db.ProductionWorkCenters.Add(wc);
        db.MaterialItems.AddRange(fg, rm);
        await db.SaveChangesAsync();

        db.MaterialStocks.Add(new MaterialStock { MaterialItemId = rm.MaterialItemId, WarehouseId = wh.WarehouseId, OnHandQuantity = 80m, ReservedQuantity = 20m, IsActive = true });
        var order = new ProductionOrder { OrderNumber = "PO-200", MaterialItemId = fg.MaterialItemId, ProductionWorkCenterId = wc.ProductionWorkCenterId, PlannedQuantity = 100m, Status = "Planned" };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        var recipeSvc = new ProductionRecipeService(db);
        var recipe = await recipeSvc.CreateAsync(new CreateProductionRecipeInput("RCP-200", "Recipe 200", "FG-200", "Product 200", 1, "Hybrid", 10m, "KG", null));
        await recipeSvc.AddItemAsync(new AddProductionRecipeItemInput(recipe.ProductionRecipeId, 10, "RM-01", "Resin", "RawMaterial", 10m, "KG", 0m, true, null));

        var svc = new ProductionPlanningService(db, recipeSvc);
        var summary = await svc.CheckOrderMaterialShortageAsync(order.ProductionOrderId);

        Assert.True(summary.HasRecipe);
        Assert.True(summary.HasShortage);
        Assert.Equal(1, summary.ShortageLineCount);
        var line = Assert.Single(summary.Lines);
        Assert.Equal(100m, line.RequiredQuantity);
        Assert.Equal(60m, line.AvailableQuantity);
        Assert.Equal(40m, line.ShortageQuantity);
        Assert.Equal("Shortage", line.Status);
    }
}
