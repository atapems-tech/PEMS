using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Cmms;

/// <summary>
/// B10: material on a work order from start to end: use, stock taken (Issue), return (Return, less cost), closing, and the final cost in MaintenanceHistory.
/// </summary>
public class WorkOrderMaterialIntegrationTests : WorkOrderGovernanceTestBase
{
    [Fact]
    public async Task B10_issue_return_and_final_cost_flow_end_to_end()
    {
        var id = await CreateAsync("Corrective"); await RunToInProgressAsync(id);
        var emp = Executor.EmployeeId!.Value;
        Ctx.Set<EmployeeLaborRate>().Add(new EmployeeLaborRate { EmployeeId = emp, RateType = "Normal", Rate = 100, EffectiveFrom = DateTime.Today.AddYears(-1), IsActive = true });
        var item = new MaterialItem { MaterialCode = "SEAL-1", Description = "Mechanical seal", IsStockItem = true, IsActive = true };
        var wh = new Warehouse { Code = "WH-1", Name = "Main", IsActive = true };
        Ctx.AddRange(item, wh);
        Ctx.Users.Add(new ApplicationUser { Id = 90, UserName = "exec", NormalizedUserName = "EXEC", EmployeeId = emp, Email = "e@t.local" });
        await Ctx.SaveChangesAsync();
        Ctx.Set<MaterialStock>().Add(new MaterialStock { MaterialItemId = item.MaterialItemId, WarehouseId = wh.WarehouseId, OnHandQuantity = 10, IsActive = true });
        await Ctx.SaveChangesAsync();

        var page = new WorkOrderPage(this, Executor);

        decimal OnHand() => Ctx.Set<MaterialStock>().AsNoTracking().Single().OnHandQuantity;

        // 1) use: the stock falls, an Issue and a usage row with its cost are written
        await page.AddSpareUsage(id, item.MaterialItemId, 4, 50, null);
        Assert.Equal(6, OnHand());
        var usage = await Ctx.Set<MaintenanceSpareUsage>().AsNoTracking().SingleAsync();
        Assert.Equal(200, usage.TotalCost);
        Assert.Single(Ctx.Set<InventoryTransaction>().Where(t => t.TransactionType == "Issue" && t.WorkOrderId == id));

        // 2) more than the stock: refused with a clear message, the stock stays
        await page.AddSpareUsage(id, item.MaterialItemId, 50, 50, null);
        Assert.Contains("Not enough stock", page.Error!);
        Assert.Contains("Mechanical seal\": 6", page.Error!);
        Assert.Equal(6, OnHand());

        // 3) one returned: the stock rises, the net cost falls
        await page.ReturnSpareUsage(usage.MaintenanceSpareUsageId, id, 1, "unused");
        Assert.Equal(7, OnHand());
        Assert.Equal(150, (await Ctx.Set<MaintenanceSpareUsage>().AsNoTracking().SingleAsync()).TotalCost);
        Assert.Single(Ctx.Set<InventoryTransaction>().Where(t => t.TransactionType == "Return"));

        // 4) returning more than was used is refused
        await page.ReturnSpareUsage(usage.MaintenanceSpareUsageId, id, 99, "x");
        Assert.NotNull(page.Error);
        Assert.Equal(7, OnHand());

        // 5) labour and closing: the final cost is labour plus the net part (3 x 50), and it is frozen
        await page.AddLaborEntry(id, emp, null, DateTime.Today, 2, 0, null);
        await Do(id, "record-completion", Executor, null, Data()); await Do(id, "send-verification", Executor);
        await Do(id, "verify", Verifier); await Do(id, "close", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);
        var history = await Ctx.Set<MaintenanceHistory>().AsNoTracking().SingleAsync(m => m.WorkOrderId == id);
        Assert.Equal(200 + 150, history.Cost);
    }
}
