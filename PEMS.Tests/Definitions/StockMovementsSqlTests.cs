using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1470, heavy: the shipped stock movements run in the started program against a database: what a movement writes to the balance, the
/// reservation, the line and the ledger. The rules of the parts stand in <see cref="RecordPostingTests"/>.
/// </summary>
public sealed class StockMovementsSqlTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string User = "stock-keeper";
    private readonly WebApplicationFactory<Program> _program;

    public StockMovementsSqlTests(WebApplicationFactory<Program> program)
    {
        PemsDbContextFactory.EnsureRegressionDatabase();
        _program = program.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:PEMSConnection", PemsDbContextFactory.ConnectionString)).Opened();
    }

    [Fact]
    public async Task Stock_is_received_moved_reserved_and_issued_and_never_more_than_there_is()
    {
        await using var scope = _program.Services.CreateAsyncScope();
        await using var db = new TestTables(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(PemsDbContextFactory.ConnectionString).Options);
        var requester = await PersonAsync(db, "stock-requester");
        await PersonAsync(db, User);
        var item = new MaterialItem { MaterialCode = "STK-1", Description = "Gasket" };
        var (from, to) = (new Warehouse { Code = "STK-A", Name = "A" }, new Warehouse { Code = "STK-B", Name = "B" });
        db.AddRange(item, from, to);
        await db.SaveChangesAsync();
        var actions = scope.ServiceProvider.GetRequiredService<ActionExecutor>();

        async Task<ActionResult> RunAsync(string action, params (string Name, object Value)[] values)
            => await actions.RunAsync(action, new ActionInvocation(values.ToDictionary(v => v.Name, v => (string?)v.Value.ToString()), "en", ["SystemAdmin"], User), "core", default);
        async Task DoneAsync(string action, params (string Name, object Value)[] values)
        {
            var result = await RunAsync(action, values);
            Assert.True(result.Status == ActionStatus.Ok, $"{action}: {result.Status} {result.Outcome?.Reason?.Resolve(System.Globalization.CultureInfo.InvariantCulture)}");
        }
        async Task<(decimal OnHand, decimal Reserved)> StockAsync(Warehouse at)
        {
            var row = await db.MaterialStocks.AsNoTracking().SingleAsync(s => s.MaterialItemId == item.MaterialItemId && s.WarehouseId == at.WarehouseId);
            return (row.OnHandQuantity, row.ReservedQuantity);
        }

        await DoneAsync("material-stock-receive", ("materialItemId", item.MaterialItemId), ("warehouseId", from.WarehouseId), ("quantity", 10));
        Assert.Equal((10m, 0m), await StockAsync(from));   // the first receipt makes the balance row

        (string, object)[] Move(int quantity) => [("materialItemId", item.MaterialItemId), ("fromWarehouseId", from.WarehouseId), ("toWarehouseId", to.WarehouseId), ("quantity", quantity)];
        Assert.NotEqual(ActionStatus.Ok, (await RunAsync("material-stock-transfer", Move(11))).Status);
        Assert.Equal((10m, 0m), await StockAsync(from));
        await DoneAsync("material-stock-transfer", Move(4));
        Assert.Equal((6m, 0m), await StockAsync(from));
        Assert.Equal((4m, 0m), await StockAsync(to));

        // a requisition of 5: reserved, 2 of them issued by the line, then the rest; more than the reservation is refused
        var requisition = await InsertAsync(db, """
            INSERT INTO StoreRequisitions (RequisitionNumber, Status, WarehouseId, RequestedById, RequestedDate, IsActive, CreatedDate)
            OUTPUT INSERTED.StoreRequisitionId VALUES ('STK-R1', 'Approved', @p0, @p1, SYSDATETIME(), 1, SYSDATETIME())
            """, from.WarehouseId, requester);
        var line = await InsertAsync(db, """
            INSERT INTO StoreRequisitionLines (StoreRequisitionId, MaterialItemId, RequestedQuantity, ApprovedQuantity, IssuedQuantity, IsActive, CreatedDate)
            OUTPUT INSERTED.StoreRequisitionLineId VALUES (@p0, @p1, 5, 5, 0, 1, SYSDATETIME())
            """, requisition, item.MaterialItemId);
        (string, object)[] Line(int quantity) => [("id", requisition), ("lineId", line), ("quantity", quantity)];

        await DoneAsync("store-requisition-advance", ("id", requisition));
        Assert.Equal((6m, 5m), await StockAsync(from));
        Assert.NotEqual(ActionStatus.Ok, (await RunAsync("store-requisition-issue-line", Line(6))).Status);
        Assert.Equal((6m, 5m), await StockAsync(from));
        await DoneAsync("store-requisition-issue-line", Line(2));
        Assert.Equal((4m, 3m), await StockAsync(from));
        await DoneAsync("store-requisition-issue-all", ("id", requisition));
        Assert.Equal((1m, 0m), await StockAsync(from));

        var ledger = await db.InventoryTransactions.AsNoTracking().Where(t => t.MaterialItemId == item.MaterialItemId).OrderBy(t => t.InventoryTransactionId)
            .Select(t => new { t.TransactionType, t.Quantity }).ToListAsync();
        Assert.Equal(["Receipt 10", "TransferOut 4", "TransferIn 4", "Reservation 5", "Issue 2", "Issue 3"], ledger.Select(t => $"{t.TransactionType} {t.Quantity:0.##}"));
    }

    private static async Task<int> PersonAsync(TestTables db, string name)
    {
        var department = new Department { Code = name, Name = name, IsActive = true };
        db.Add(department);
        await db.SaveChangesAsync();
        var employee = new Employee
        {
            PersonnelCode = name, FirstName = name, LastName = "Test", DepartmentId = department.DepartmentId, DisciplineId = (await db.Disciplines.FirstAsync()).DisciplineId,
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        db.Users.Add(new ApplicationUser { UserName = name, NormalizedUserName = name.ToUpperInvariant(), FullName = name, EmployeeId = employee.EmployeeId });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static async Task<int> InsertAsync(TestTables db, string sql, params object[] values)
        => (await db.Database.SqlQueryRaw<int>(sql, values.Select((v, i) => (object)new SqlParameter("p" + i, v)).ToArray()).ToListAsync()).Single();
}
