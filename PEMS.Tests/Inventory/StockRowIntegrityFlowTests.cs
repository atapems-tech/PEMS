using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Web.Functions.Warehouse;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Inventory;

/// <summary>
/// Phase 2 / P4: the MRS import on stock rows (InMemory): a second import reuses the one row; duplicate rows stop the row with no posting.
/// The IRN path is the step approve of the flow warehouse.irn (a record.post effect), tested in IrnFlowShippedTests and RecordPostingTests.
/// </summary>
public class StockRowIntegrityFlowTests
{
    // ───────── MRS Import ─────────

    private static MemoryStream Workbook(params string[][] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Sheet1");
        var headers = new[] { "DESCRIPTION PACKING LIST", "MRS NO", "QTY RECEIVED" };
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++) ws.Cell(r + 2, c + 1).Value = rows[r][c];
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static async Task<(int BatchId, int RowId)> StageAsync(MrsImportService svc, PEMSDbContext ctx)
    {
        using var wb = Workbook(new[] { "P4 Gasket 4 inch", "WH-A-0026", "10" });
        var (ok, err, batchId) = await svc.StageFromExcelAsync(wb, "p4.xlsx", null, null);
        Assert.True(ok, err);
        var row = await ctx.MrsImportRows.SingleAsync(x => x.MrsImportBatchId == batchId);
        return (batchId!.Value, row.MrsImportRowId);
    }

    [Fact]
    public async Task MrsImport_SecondImportReusesTheSingleNullLocationRow()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("P4Mrs_" + Guid.NewGuid().ToString("N"));
        ctx.Warehouses.Add(new Warehouse { Code = "WH-A", Name = "A", IsActive = true });
        await ctx.SaveChangesAsync();
        var svc = new MrsImportService(ctx, new VendorService(ctx));

        var first = await StageAsync(svc, ctx);
        var (ok1, e1, c1, _) = await svc.CommitAsync(first.BatchId, new List<int> { first.RowId }, null);
        Assert.True(ok1, e1); Assert.Equal(1, c1);
        var second = await StageAsync(svc, ctx);
        var (ok2, e2, c2, _) = await svc.CommitAsync(second.BatchId, new List<int> { second.RowId }, null);
        Assert.True(ok2, e2); Assert.Equal(1, c2);

        var stock = await ctx.MaterialStocks.SingleAsync();
        Assert.Equal(20m, stock.OnHandQuantity);
        Assert.Equal(2, await ctx.InventoryTransactions.CountAsync(t => t.ReferenceType == "MrsImport"));
    }

    [Fact]
    public async Task MrsImport_DuplicateNullLocationRows_PostsNothing_AndReportsAmbiguityOnTheRow()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("P4MrsDup_" + Guid.NewGuid().ToString("N"));
        ctx.Warehouses.Add(new Warehouse { Code = "WH-A", Name = "A", IsActive = true });
        await ctx.SaveChangesAsync();
        var svc = new MrsImportService(ctx, new VendorService(ctx));

        var first = await StageAsync(svc, ctx);
        var (ok1, e1, _, _) = await svc.CommitAsync(first.BatchId, new List<int> { first.RowId }, null);
        Assert.True(ok1, e1);
        var original = await ctx.MaterialStocks.SingleAsync();
        ctx.MaterialStocks.Add(new MaterialStock { MaterialItemId = original.MaterialItemId, WarehouseId = original.WarehouseId, OnHandQuantity = 99, IsActive = true });
        await ctx.SaveChangesAsync();
        var txBefore = await ctx.InventoryTransactions.CountAsync();

        var second = await StageAsync(svc, ctx);
        await svc.CommitAsync(second.BatchId, new List<int> { second.RowId }, null);

        ctx.ChangeTracker.Clear();
        var row = await ctx.MrsImportRows.SingleAsync(r => r.MrsImportRowId == second.RowId);
        Assert.Contains("MaterialStockId", row.ErrorMessage);
        Assert.Equal(txBefore, await ctx.InventoryTransactions.CountAsync());
        Assert.Equal(new[] { 10m, 99m }, (await ctx.MaterialStocks.OrderBy(x => x.MaterialStockId).Select(x => x.OnHandQuantity).ToListAsync()).ToArray());
    }
}
