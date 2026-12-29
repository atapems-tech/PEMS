using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// Phase 2 / P4 (Audit B) - برگشت قطعه‌ی Work Order فقط به انبار/محل مبدأ ثبت‌شده در تراکنش Issue؛ بدون حدس «بیشترین موجودی».
/// </summary>
public class WorkOrderSpareShippedTests
{
    private sealed class Allowed : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? asked, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class Direct : IActionTransaction
    {
        public Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct) => body();
    }

    /// <summary>Runs the shipped action over the in-memory database, without the check of the work order and its log (they have tests of their own).</summary>
    private static async Task<(bool Success, string? Error, string? ErrorFa)> RunAsync(PEMSDbContext db, string action, params (string Name, object? Value)[] values)
    {
        var parameters = (JsonObject)ShippedDefinitions.Payload("action", action)["parameters"]!.DeepClone();
        var steps = parameters["steps"]!.AsArray();
        for (var log = 0; log < 2; log++) steps.RemoveAt(steps.Count - 1);   // the access log and the change log
        steps.RemoveAt(0);
        var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionAccess>(new Allowed())
            .AddSingleton<IEnumerable<IActionHandler>>(sp =>
            {
                var scopes = sp.GetRequiredService<IServiceScopeFactory>();
                return [new ValuesComputeStep(), .. InMemoryRecordSteps.All(scopes)];
            }).BuildServiceProvider();
        var outcome = await new StepsAction(services, new Direct()).ExecuteAsync(new ActionInvocation(
            values.ToDictionary(v => v.Name, v => Convert.ToString(v.Value, CultureInfo.InvariantCulture)), "en", [], "u", parameters, null, null), default);
        return (outcome.Ok, outcome.FormError?.Resolve(CultureInfo.GetCultureInfo("en")), outcome.FormError?.Resolve(CultureInfo.GetCultureInfo("fa")));
    }

    private static Task<(bool Success, string? Error, string? ErrorFa)> ReturnAsync(PEMSDbContext db, int usage, int workOrder, decimal quantity, string? reason = null)
        => RunAsync(db, "work-order-return-spare-usage", ("maintenanceSpareUsageId", usage), ("workOrderId", workOrder), ("returnQuantity", quantity), ("reason", reason));

    private static Task<(bool Success, string? Error, string? ErrorFa)> UseAsync(PEMSDbContext db, int item, int workOrder, decimal quantity, decimal? unitCost)
        => RunAsync(db, "work-order-add-spare-usage", ("materialItemId", item), ("workOrderId", workOrder), ("quantity", quantity), ("unitCost", unitCost));

    private sealed class Env
    {
        public required PEMSDbContext Db { get; init; }
        public int Item, WhA, WhB, Loc, Wo1, Wo2;
    }

    private static async Task<Env> NewAsync()
    {
        var db = PemsDbContextFactory.CreateInMemory("p4wo_" + Guid.NewGuid().ToString("N"));
        var a = new Warehouse { Code = "WH-A", Name = "A", IsActive = true };
        var b = new Warehouse { Code = "WH-B", Name = "B", IsActive = true };
        var item = new MaterialItem { MaterialCode = "M-1", Description = "Seal", IsStockItem = true, IsActive = true };
        var wo1 = new WorkOrder { WorkOrderNumber = "WO-1", EquipmentId = 1, Status = "Open" };
        var wo2 = new WorkOrder { WorkOrderNumber = "WO-2", EquipmentId = 1, Status = "Open" };
        db.AddRange(a, b, item, wo1, wo2);
        await db.SaveChangesAsync();
        var loc = new StorageLocation { WarehouseId = b.WarehouseId, Code = "B-01", Name = "B1", IsActive = true };
        db.Set<StorageLocation>().Add(loc);
        await db.SaveChangesAsync();
        return new Env { Db = db, Item = item.MaterialItemId, WhA = a.WarehouseId, WhB = b.WarehouseId, Loc = loc.StorageLocationId, Wo1 = wo1.WorkOrderId, Wo2 = wo2.WorkOrderId };
    }

    private static MaterialStock Stock(Env e, int wh, int? loc, decimal onHand) =>
        new() { MaterialItemId = e.Item, WarehouseId = wh, StorageLocationId = loc, OnHandQuantity = onHand, IsActive = true };

    /// <summary>همان ثبتی که AddSpareUsage می‌کند: Usage + Issue(ReferenceType=WorkOrder, WorkOrderId) از یک کلید مشخص.</summary>
    private static async Task<int> IssueAsync(Env e, int wo, int wh, int? loc, decimal qty, decimal? unitCost = 10)
    {
        var usage = new MaintenanceSpareUsage { WorkOrderId = wo, MaterialItemId = e.Item, Quantity = qty, UnitCost = unitCost, TotalCost = unitCost * qty, IsActive = true };
        e.Db.Set<MaintenanceSpareUsage>().Add(usage);
        e.Db.Set<InventoryTransaction>().Add(new InventoryTransaction
        {
            MaterialItemId = e.Item, WarehouseId = wh, StorageLocationId = loc, TransactionType = "Issue", Quantity = qty,
            ReferenceType = "WorkOrder", ReferenceId = wo, WorkOrderId = wo
        });
        await e.Db.SaveChangesAsync();
        return usage.MaintenanceSpareUsageId;
    }

    [Fact]
    public async Task Return_GoesToTheOriginalWarehouseAndLocation_NotToTheRowWithTheHighestOnHand()
    {
        var e = await NewAsync();
        var origin = Stock(e, e.WhB, e.Loc, 2);          // مبدأ: کم‌موجودی
        var richer = Stock(e, e.WhA, null, 500);          // ردیف دیگر با موجودی بیشتر (هدف رفتار قبلی)
        e.Db.Set<MaterialStock>().AddRange(origin, richer);
        await e.Db.SaveChangesAsync();
        var usageId = await IssueAsync(e, e.Wo1, e.WhB, e.Loc, 5);

        var (ok, err, _) = await ReturnAsync(e.Db, usageId, e.Wo1, 3);

        Assert.True(ok, err);
        e.Db.ChangeTracker.Clear();
        Assert.Equal(5m, (await e.Db.Set<MaterialStock>().SingleAsync(s => s.MaterialStockId == origin.MaterialStockId)).OnHandQuantity);
        Assert.Equal(500m, (await e.Db.Set<MaterialStock>().SingleAsync(s => s.MaterialStockId == richer.MaterialStockId)).OnHandQuantity);
        var ret = await e.Db.Set<InventoryTransaction>().SingleAsync(t => t.TransactionType == "Return");
        Assert.Equal((e.WhB, (int?)e.Loc), (ret.WarehouseId, ret.StorageLocationId));
        var usage = await e.Db.Set<MaintenanceSpareUsage>().SingleAsync();
        Assert.Equal(3m, usage.ReturnedQuantity);
        Assert.Equal(20m, usage.TotalCost);               // 10 × (5 − 3)
    }

    [Fact]
    public async Task Return_WithNoLocationOrigin_StaysInTheNullLocationRow_EvenWhenALocationRowHoldsMore()
    {
        var e = await NewAsync();
        var locA = new StorageLocation { WarehouseId = e.WhA, Code = "A-01", Name = "A1", IsActive = true };
        e.Db.Set<StorageLocation>().Add(locA);
        await e.Db.SaveChangesAsync();
        var nullRow = Stock(e, e.WhA, null, 1);
        var locRow = Stock(e, e.WhA, locA.StorageLocationId, 900);
        e.Db.Set<MaterialStock>().AddRange(nullRow, locRow);
        await e.Db.SaveChangesAsync();
        var usageId = await IssueAsync(e, e.Wo1, e.WhA, null, 4);

        var (ok, err, _) = await ReturnAsync(e.Db, usageId, e.Wo1, 2);

        Assert.True(ok, err);
        e.Db.ChangeTracker.Clear();
        Assert.Equal(3m, (await e.Db.Set<MaterialStock>().SingleAsync(s => s.MaterialStockId == nullRow.MaterialStockId)).OnHandQuantity);
        Assert.Equal(900m, (await e.Db.Set<MaterialStock>().SingleAsync(s => s.MaterialStockId == locRow.MaterialStockId)).OnHandQuantity);
    }

    [Fact]
    public async Task Return_WhenIssuesCameFromSeveralWarehouses_FailsWithDiagnostics_AndChangesNothing()
    {
        var e = await NewAsync();
        e.Db.Set<MaterialStock>().AddRange(Stock(e, e.WhA, null, 10), Stock(e, e.WhB, e.Loc, 10));
        await e.Db.SaveChangesAsync();
        var usageId = await IssueAsync(e, e.Wo1, e.WhA, null, 4);
        await IssueAsync(e, e.Wo1, e.WhB, e.Loc, 2);

        var (ok, err, errFa) = await ReturnAsync(e.Db, usageId, e.Wo1, 1);

        Assert.False(ok);
        Assert.Contains("several warehouses", err);
        Assert.Contains($"(warehouses {e.WhA}, {e.WhB}; locations {e.Loc})", err);   // SCRUM-1383: the places are named
        Assert.Contains("چند انبار", errFa);
        e.Db.ChangeTracker.Clear();
        Assert.Equal(new[] { 10m, 10m }, (await e.Db.Set<MaterialStock>().OrderBy(s => s.MaterialStockId).Select(s => s.OnHandQuantity).ToListAsync()).ToArray());
        Assert.DoesNotContain(await e.Db.Set<InventoryTransaction>().ToListAsync(), t => t.TransactionType == "Return");
        Assert.Null((await e.Db.Set<MaintenanceSpareUsage>().OrderBy(u => u.MaintenanceSpareUsageId).FirstAsync()).ReturnedQuantity);
    }

    [Fact]
    public async Task Return_WhenNoIssueTransactionExists_FailsInsteadOfGuessing()
    {
        var e = await NewAsync();
        e.Db.Set<MaterialStock>().Add(Stock(e, e.WhA, null, 10));
        var usage = new MaintenanceSpareUsage { WorkOrderId = e.Wo1, MaterialItemId = e.Item, Quantity = 4, IsActive = true };
        e.Db.Set<MaintenanceSpareUsage>().Add(usage);
        await e.Db.SaveChangesAsync();

        var (ok, err, _) = await ReturnAsync(e.Db, usage.MaintenanceSpareUsageId, e.Wo1, 1);

        Assert.False(ok);
        Assert.Contains("Issue", err);
        e.Db.ChangeTracker.Clear();
        Assert.Equal(10m, (await e.Db.Set<MaterialStock>().SingleAsync()).OnHandQuantity);
        Assert.Empty(await e.Db.Set<InventoryTransaction>().ToListAsync());
    }

    [Fact]
    public async Task Return_ForAUsageOfAnotherWorkOrder_IsNotFound_AndIssuesOfOtherWorkOrdersAreIgnored()
    {
        var e = await NewAsync();
        e.Db.Set<MaterialStock>().AddRange(Stock(e, e.WhA, null, 10), Stock(e, e.WhB, e.Loc, 10));
        await e.Db.SaveChangesAsync();
        var usageWo1 = await IssueAsync(e, e.Wo1, e.WhA, null, 4);
        await IssueAsync(e, e.Wo2, e.WhB, e.Loc, 4);      // Issue مربوط به WO دیگر نباید ابهام بسازد

        var wrong = await ReturnAsync(e.Db, usageWo1, e.Wo2, 1);
        Assert.Equal((false, "The spare usage was not found."), (wrong.Success, wrong.Error));

        var right = await ReturnAsync(e.Db, usageWo1, e.Wo1, 1);
        Assert.True(right.Success, right.Error);
        e.Db.ChangeTracker.Clear();
        Assert.Equal(11m, (await e.Db.Set<MaterialStock>().SingleAsync(s => s.WarehouseId == e.WhA)).OnHandQuantity);
    }

    [Fact]
    public async Task Return_MoreThanOutstanding_IsRejected_AndRepeatedReturnsAccumulateWithoutExceedingTheIssue()
    {
        var e = await NewAsync();
        e.Db.Set<MaterialStock>().Add(Stock(e, e.WhA, null, 0));
        await e.Db.SaveChangesAsync();
        var usageId = await IssueAsync(e, e.Wo1, e.WhA, null, 5);

        Assert.True((await ReturnAsync(e.Db, usageId, e.Wo1, 3)).Success);
        var over = await ReturnAsync(e.Db, usageId, e.Wo1, 3);
        Assert.False(over.Success);
        Assert.Contains("2", over.Error);
        Assert.True((await ReturnAsync(e.Db, usageId, e.Wo1, 2)).Success);

        e.Db.ChangeTracker.Clear();
        Assert.Equal(5m, (await e.Db.Set<MaterialStock>().SingleAsync()).OnHandQuantity);
        Assert.Equal(2, await e.Db.Set<InventoryTransaction>().CountAsync(t => t.TransactionType == "Return"));
        Assert.Equal(5m, (await e.Db.Set<MaintenanceSpareUsage>().SingleAsync()).ReturnedQuantity);
    }

    [Fact]
    public async Task Return_WhenTheOriginHasDuplicateStockRows_FailsSafely_UsageAndLedgerUntouched()
    {
        var e = await NewAsync();
        e.Db.Set<MaterialStock>().AddRange(Stock(e, e.WhA, null, 1), Stock(e, e.WhA, null, 2));
        await e.Db.SaveChangesAsync();
        var usageId = await IssueAsync(e, e.Wo1, e.WhA, null, 4);

        var (ok, err, _) = await ReturnAsync(e.Db, usageId, e.Wo1, 1);

        Assert.False(ok);
        Assert.Contains("Several rows of warehouse.stock", err);
        e.Db.ChangeTracker.Clear();
        Assert.Null((await e.Db.Set<MaintenanceSpareUsage>().SingleAsync()).ReturnedQuantity);
        Assert.DoesNotContain(await e.Db.Set<InventoryTransaction>().ToListAsync(), t => t.TransactionType == "Return");
    }

    [Fact]
    public async Task A_return_without_a_reason_names_the_work_order_and_a_return_of_nothing_is_refused()
    {
        var e = await NewAsync();
        e.Db.Set<MaterialStock>().Add(Stock(e, e.WhA, null, 0));
        await e.Db.SaveChangesAsync();
        var usageId = await IssueAsync(e, e.Wo1, e.WhA, null, 5, unitCost: null);

        Assert.Equal((false, "The returned quantity must be greater than zero."), await ReturnAsync(e.Db, usageId, e.Wo1, 0) is var none ? (none.Success, none.Error) : default);
        Assert.True((await ReturnAsync(e.Db, usageId, e.Wo1, 1)).Success);

        var ret = await e.Db.Set<InventoryTransaction>().SingleAsync(t => t.TransactionType == "Return");
        Assert.Equal(("Manual", (int?)null, "Returned from work order #" + e.Wo1), (ret.ReferenceType, ret.WorkOrderId, ret.Reason));
        Assert.Null((await e.Db.Set<MaintenanceSpareUsage>().SingleAsync()).TotalCost);   // no unit cost: no total
    }

    [Fact]
    public async Task A_use_takes_the_stock_row_with_the_most_available_and_writes_the_usage_and_the_issue()
    {
        var e = await NewAsync();
        var held = Stock(e, e.WhA, null, 50); held.ReservedQuantity = 48;   // most on hand, little available
        var best = Stock(e, e.WhB, e.Loc, 10);
        var off = Stock(e, e.WhB, null, 900); off.IsActive = false;
        e.Db.Set<MaterialStock>().AddRange(held, best, off);
        await e.Db.SaveChangesAsync();

        var (ok, err, _) = await UseAsync(e.Db, e.Item, e.Wo1, 4, 2.5m);

        Assert.True(ok, err);
        Assert.Equal(new[] { 50m, 6m, 900m }, await e.Db.Set<MaterialStock>().OrderBy(s => s.MaterialStockId).Select(s => s.OnHandQuantity).ToArrayAsync());
        var usage = await e.Db.Set<MaintenanceSpareUsage>().SingleAsync();
        Assert.Equal((e.Wo1, e.Item, 4m, (decimal?)2.5m, (decimal?)10m, true), (usage.WorkOrderId, usage.MaterialItemId, usage.Quantity, usage.UnitCost, usage.TotalCost, usage.IsActive));
        var issue = await e.Db.Set<InventoryTransaction>().SingleAsync();
        Assert.Equal(("Issue", 4m, "WorkOrder", (int?)e.Wo1, (int?)e.Wo1, e.WhB, (int?)e.Loc), (issue.TransactionType, issue.Quantity, issue.ReferenceType, issue.ReferenceId, issue.WorkOrderId, issue.WarehouseId, issue.StorageLocationId));
        Assert.Equal("Used in work order #" + e.Wo1, issue.Reason);
    }

    [Theory]
    [InlineData(0, null, "The used quantity must be greater than zero.")]
    [InlineData(1, -1, "The unit cost cannot be negative.")]
    [InlineData(3, null, "Not enough stock - available quantity of \"Seal\": 2.")]
    public async Task A_use_that_does_not_hold_is_refused_and_writes_nothing(int quantity, int? unitCost, string message)
    {
        var e = await NewAsync();
        var stock = Stock(e, e.WhA, null, 5); stock.ReservedQuantity = 3;
        e.Db.Set<MaterialStock>().Add(stock);
        await e.Db.SaveChangesAsync();

        var (ok, err, _) = await UseAsync(e.Db, e.Item, e.Wo1, quantity, unitCost);

        Assert.Equal((false, message), (ok, err));
        Assert.Equal(5m, (await e.Db.Set<MaterialStock>().AsNoTracking().SingleAsync()).OnHandQuantity);
        Assert.Empty(await e.Db.Set<MaintenanceSpareUsage>().ToListAsync());
        Assert.Empty(await e.Db.Set<InventoryTransaction>().ToListAsync());
    }

    [Fact]
    public async Task A_use_of_an_unknown_material_or_without_any_stock_row_is_refused()
    {
        var e = await NewAsync();
        Assert.Equal("The material item was not found or is inactive.", (await UseAsync(e.Db, 999, e.Wo1, 1, null)).Error);
        Assert.Contains("Not enough stock - available quantity of ", (await UseAsync(e.Db, e.Item, e.Wo1, 1, null)).Error);
    }

    [Theory]
    [InlineData("work-order-add-spare-usage")]
    [InlineData("work-order-return-spare-usage")]
    public void Both_actions_are_one_transaction_that_starts_with_the_gate_of_the_work_order_and_ends_with_its_log(string action)
    {
        var payload = ShippedDefinitions.Payload("action", action);
        Assert.Equal(("action.steps", "WorkOrder.Edit"), ((string?)payload["handler"], (string?)payload["permission"]));
        Assert.Null(payload["parameters"]!["transaction"]);
        var steps = payload["parameters"]!["steps"]!.AsArray();
        Assert.Equal(("actuals", "work.order-change"), ((string?)steps[0]!["parameters"]!["gate"], (string?)steps[^1]!["parameters"]!["model"]));
        foreach (var step in steps.Where(s => (string?)s!["handler"] == "record.read")) Assert.Empty(new RecordReadAction(null!).ValidateParameters((JsonObject)step!["parameters"]!));
        foreach (var step in steps.Where(s => (string?)s!["handler"] == "record.post")) Assert.Empty(new RecordPostAction(null!).ValidateParameters((JsonObject)step!["parameters"]!));
    }
}
