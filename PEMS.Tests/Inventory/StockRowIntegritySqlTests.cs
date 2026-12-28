using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Inventory;

/// <summary>
/// Phase 2 / P4 - اثبات روی SQL Server واقعیِ یک‌بارمصرف (PEMS_TEST_STOCKROW_*، هرگز PEMSDB): ایندکس یکتای NULL-location،
/// و Migration (Pre-flight / ساخت ایندکس / Down).
/// </summary>
public class StockRowIntegritySqlTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261008075704_OrganizationAssignmentEmployeeIndex";
    private const string IndexName = "UX_MaterialStocks_Item_Warehouse_NoLocation";

    private readonly string _dbName = "PEMS_TEST_STOCKROW_" + Guid.NewGuid().ToString("N")[..12];
    private string _connection = "";

    public Task InitializeAsync()
    {
        _connection = new SqlConnectionStringBuilder(PemsDbContextFactory.ConnectionString) { InitialCatalog = _dbName }.ConnectionString;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        var master = new SqlConnectionStringBuilder(_connection) { InitialCatalog = "master" }.ConnectionString;
        await using var c = new SqlConnection(master);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"IF DB_ID('{_dbName}') IS NOT NULL BEGIN ALTER DATABASE [{_dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_dbName}]; END";
        await cmd.ExecuteNonQueryAsync();
    }

    private DbContextOptions<PEMSDbContext> Options => new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(_connection).Options;

    private PEMSDbContext NewCtx() => new TestTables(Options);

    private async Task<PEMSDbContext> MigratedAsync()
    {
        await using (var schema = new PEMSDbContext(Options)) await schema.Database.MigrateAsync();
        return NewCtx();
    }

    private static async Task<(int Item, int Wh)> SeedKeysAsync(PEMSDbContext ctx)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var wh = new Warehouse { Code = "W" + tag, Name = "W " + tag, IsActive = true };
        var item = new MaterialItem { MaterialCode = "M" + tag, Description = "item " + tag, IsActive = true, IsStockItem = true };
        ctx.AddRange(wh, item);
        await ctx.SaveChangesAsync();
        return (item.MaterialItemId, wh.WarehouseId);
    }

    private async Task<bool> IndexExistsAsync()
    {
        await using var ctx = NewCtx();
        var n = await ctx.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS Value FROM sys.indexes WHERE name = '{IndexName}' AND object_id = OBJECT_ID('MaterialStocks')").SingleAsync();
        return n == 1;
    }

    // ───────── ایندکس ─────────

    [Fact]
    public async Task Index_RejectsADuplicateNullLocationRow_ButAllowsDistinctLocationsAndWarehouses()
    {
        await using var ctx = await MigratedAsync();
        var (item, wh) = await SeedKeysAsync(ctx);
        var (_, wh2) = await SeedKeysAsync(ctx);
        var loc = new StorageLocation { WarehouseId = wh, Code = "L1", Name = "L1", IsActive = true };
        ctx.StorageLocations.Add(loc);
        await ctx.SaveChangesAsync();

        ctx.Set<MaterialStock>().Add(new MaterialStock { MaterialItemId = item, WarehouseId = wh, IsActive = true });
        await ctx.SaveChangesAsync();
        ctx.Set<MaterialStock>().Add(new MaterialStock { MaterialItemId = item, WarehouseId = wh, StorageLocationId = loc.StorageLocationId, IsActive = true });   // محل متفاوت: مجاز
        ctx.Set<MaterialStock>().Add(new MaterialStock { MaterialItemId = item, WarehouseId = wh2, IsActive = true });                                             // انبار متفاوت: مجاز
        await ctx.SaveChangesAsync();

        ctx.Set<MaterialStock>().Add(new MaterialStock { MaterialItemId = item, WarehouseId = wh, IsActive = true });                                              // تکراری NULL-location
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
        Assert.Contains((ex.InnerException as SqlException)?.Number ?? 0, new[] { 2601, 2627 });
    }

    // ───────── Migration ─────────

    [Fact]
    public async Task Migration_WithPreExistingDuplicates_FailsPreflight_ChangesNothing_AndSucceedsAfterManualReconciliation()
    {
        await using var ctx = NewCtx();
        await using var schema = new PEMSDbContext(Options);
        var migrator = schema.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        var (item, wh) = await SeedKeysAsync(ctx);
        ctx.Set<MaterialStock>().AddRange(
            new MaterialStock { MaterialItemId = item, WarehouseId = wh, OnHandQuantity = 5, IsActive = true },
            new MaterialStock { MaterialItemId = item, WarehouseId = wh, OnHandQuantity = 9, IsActive = true });
        await ctx.SaveChangesAsync();
        Assert.False(await IndexExistsAsync());

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => migrator.MigrateAsync());
        Assert.Contains("P4 pre-flight failed", Flatten(ex));

        // هیچ ردیفی تغییر نکرد و Migration در تاریخچه ثبت نشد و ایندکس ساخته نشد
        Assert.False(await IndexExistsAsync());
        await using (var check = NewCtx())
        {
            Assert.Equal(new[] { 5m, 9m }, (await check.Set<MaterialStock>().Where(x => x.MaterialItemId == item).OrderBy(x => x.MaterialStockId).Select(x => x.OnHandQuantity).ToListAsync()).ToArray());
            Assert.DoesNotContain("20261010141504_MaterialStockNoLocationUniqueness", await check.Database.GetAppliedMigrationsAsync());
        }

        // اصلاح دستی (کار انسان، نه Migration): ردیف تکراری با تأیید حذف می‌شود، سپس Migration موفق می‌شود
        await ctx.Database.ExecuteSqlRawAsync("DELETE FROM MaterialStocks WHERE MaterialItemId = {0} AND OnHandQuantity = 9", item);
        await migrator.MigrateAsync();
        Assert.True(await IndexExistsAsync());
    }

    [Fact]
    public async Task Migration_OnCleanData_CreatesTheFilteredUniqueIndex_AndDownRemovesIt_LeavingDataUntouched()
    {
        await using var ctx = NewCtx();
        await using var schema = new PEMSDbContext(Options);
        var migrator = schema.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        var (item, wh) = await SeedKeysAsync(ctx);
        ctx.Set<MaterialStock>().Add(new MaterialStock { MaterialItemId = item, WarehouseId = wh, OnHandQuantity = 7, IsActive = true });
        await ctx.SaveChangesAsync();

        await migrator.MigrateAsync();
        Assert.True(await IndexExistsAsync());
        await using (var check = NewCtx())
        {
            var def = await check.Database.SqlQueryRaw<string>($"SELECT filter_definition AS Value FROM sys.indexes WHERE name = '{IndexName}'").SingleAsync();
            Assert.Contains("StorageLocationId", def);
            Assert.True(await check.Database.SqlQueryRaw<bool>($"SELECT is_unique AS Value FROM sys.indexes WHERE name = '{IndexName}'").SingleAsync());
        }

        await migrator.MigrateAsync(PreviousMigration);                 // Down
        Assert.False(await IndexExistsAsync());
        await using var after = NewCtx();
        Assert.Equal(7m, (await after.Set<MaterialStock>().SingleAsync(x => x.MaterialItemId == item)).OnHandQuantity);
    }

    private static string Flatten(Exception ex)
    {
        var parts = new List<string>();
        for (Exception? e = ex; e != null; e = e.InnerException) parts.Add(e.Message);
        return string.Join(" | ", parts);
    }
}
