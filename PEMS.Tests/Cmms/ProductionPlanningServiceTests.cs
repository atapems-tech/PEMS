using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using Xunit;
using PEMS.Web.Functions.Production;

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
        var recipe = new ProductionRecipe { Code = "RCP-200", Name = "Recipe 200", ProductCode = "FG-200", ProductName = "Product 200", VersionNumber = 1, ManufacturingMode = "Hybrid", BaseOutputQuantity = 10m, BaseOutputUnit = "KG", IsActive = true };
        db.ProductionRecipes.Add(recipe);
        await db.SaveChangesAsync();
        db.ProductionRecipeItems.Add(new ProductionRecipeItem { ProductionRecipeId = recipe.ProductionRecipeId, SequenceNo = 10, MaterialCode = "RM-01", MaterialName = "Resin", ItemType = "RawMaterial", StandardQuantityPerBase = 10m, Unit = "KG", ScrapAllowancePercent = 0m, IsCritical = true });
        await db.SaveChangesAsync();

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

    [Fact]
    public async Task GetOeeSummary_computes_availability_and_quality_and_leaves_performance_and_oee_unavailable_without_a_rate()
    {
        await using var db = NewDb();
        var fl = new FunctionalLocation { Code = "FL-3", Name = "Plant 3" };
        db.FunctionalLocations.Add(fl);
        await db.SaveChangesAsync();

        var wc = new ProductionWorkCenter { Code = "WC-03", Name = "Line 3", FunctionalLocationId = fl.FunctionalLocationId, IsActive = true };
        var fg = new MaterialItem { MaterialCode = "FG-300", Description = "Product 300", IsActive = true };
        db.ProductionWorkCenters.Add(wc);
        db.MaterialItems.Add(fg);
        await db.SaveChangesAsync();

        var start = new DateTime(2026, 12, 5, 8, 0, 0);
        var order = new ProductionOrder { OrderNumber = "PO-300", MaterialItemId = fg.MaterialItemId, ProductionWorkCenterId = wc.ProductionWorkCenterId, PlannedQuantity = 100m, Status = "Completed" };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        var run = new ProductionRun { ProductionOrderId = order.ProductionOrderId, ProductionWorkCenterId = wc.ProductionWorkCenterId, RunNumber = "RUN-300", Status = "Completed", StartDate = start, EndDate = start.AddMinutes(100) };
        db.ProductionRuns.Add(run);
        await db.SaveChangesAsync();

        db.ProductionDowntimeEvents.Add(new ProductionDowntimeEvent { ProductionRunId = run.ProductionRunId, ProductionWorkCenterId = wc.ProductionWorkCenterId, StartTime = start.AddMinutes(10), EndTime = start.AddMinutes(20), CauseCategory = "Equipment" });
        db.ProductionOutputs.Add(new ProductionOutput { ProductionRunId = run.ProductionRunId, MaterialItemId = fg.MaterialItemId, Quantity = 80m, OutputClassification = "Primary" });
        db.ProductionLosses.Add(new ProductionLoss { ProductionRunId = run.ProductionRunId, Quantity = 20m, LossCategory = "Scrap" });
        await db.SaveChangesAsync();

        var svc = new ProductionPlanningService(db, new ProductionRecipeService(db));
        var rows = await svc.GetOeeSummaryAsync(start.Date, start.Date);

        var row = Assert.Single(rows);
        Assert.Equal(90.0m, row.AvailabilityPercent);   // (100 - 10) / 100
        Assert.Equal(80.0m, row.QualityPercent);        // 80 / (80 + 20)
        Assert.Equal(80.0m, row.OrderAttainmentPercent); // 80 good of 100 ordered
        // SCRUM-899: no approved theoretical rate is stored, so neither number and no tier
        Assert.Null(row.PerformancePercent);
        Assert.Null(row.OeePercent);
        Assert.Equal("Unavailable", row.OeeBand);
    }

    [Fact]
    public async Task GetOeeSummary_does_not_call_two_runs_equal_in_performance_when_one_took_ten_times_as_long()
    {
        // SCRUM-899: the same order quantity and good output, once in 1 hour and once in 10 hours
        await using var db = NewDb();
        var fl = new FunctionalLocation { Code = "FL-4", Name = "Plant 4" };
        var fg = new MaterialItem { MaterialCode = "FG-400", Description = "Product 400", IsActive = true };
        db.FunctionalLocations.Add(fl);
        db.MaterialItems.Add(fg);
        await db.SaveChangesAsync();
        var start = new DateTime(2026, 12, 5, 8, 0, 0);
        var by = new MaterialItem { MaterialCode = "BY-400", Description = "By-product 400", IsActive = true };
        db.MaterialItems.Add(by);
        await db.SaveChangesAsync();
        foreach (var (code, hours) in new[] { ("WC-FAST", 1), ("WC-SLOW", 10) })
        {
            var wc = new ProductionWorkCenter { Code = code, Name = code, FunctionalLocationId = fl.FunctionalLocationId, IsActive = true };
            db.ProductionWorkCenters.Add(wc);
            await db.SaveChangesAsync();
            var order = new ProductionOrder { OrderNumber = "PO-" + code, MaterialItemId = fg.MaterialItemId, ProductionWorkCenterId = wc.ProductionWorkCenterId, PlannedQuantity = 100m, Status = "Completed" };
            db.ProductionOrders.Add(order);
            await db.SaveChangesAsync();
            var run = new ProductionRun { ProductionOrderId = order.ProductionOrderId, ProductionWorkCenterId = wc.ProductionWorkCenterId, RunNumber = "RUN-" + code, Status = "Completed", StartDate = start, EndDate = start.AddHours(hours) };
            db.ProductionRuns.Add(run);
            await db.SaveChangesAsync();
            db.ProductionOutputs.Add(new ProductionOutput { ProductionRunId = run.ProductionRunId, MaterialItemId = fg.MaterialItemId, Quantity = 100m, OutputClassification = "Primary" });
            db.ProductionOutputs.Add(new ProductionOutput { ProductionRunId = run.ProductionRunId, MaterialItemId = by.MaterialItemId, Quantity = 20m, OutputClassification = "ByProduct" });   // does not fill the order
        }
        db.ProductionWorkCenters.Add(new ProductionWorkCenter { Code = "WC-IDLE", Name = "Idle", FunctionalLocationId = fl.FunctionalLocationId, IsActive = true });
        await db.SaveChangesAsync();

        var rows = await new ProductionPlanningService(db, new ProductionRecipeService(db)).GetOeeSummaryAsync(start.Date, start.Date);

        Assert.Equal(["WC-FAST", "WC-IDLE", "WC-SLOW"], rows.Select(r => r.WorkCenterCode));
        Assert.All(rows, r => Assert.Equal(((decimal?)null, (decimal?)null), (r.PerformancePercent, r.OeePercent)));   // unavailable: not 0, not 100
        Assert.Equal(["Unavailable", "NoData", "Unavailable"], rows.Select(r => r.OeeBand));
        Assert.Equal(new decimal?[] { 100m, null, 100m }, rows.Select(r => r.OrderAttainmentPercent));
        Assert.Equal([60m, 0m, 600m], rows.Select(r => r.PlannedRunMinutes));
    }
}
