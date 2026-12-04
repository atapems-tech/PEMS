using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

/// <summary>SCRUM-652, 654: what InventoryController and InventoryTransactionController read, as operations; the same counts and the same ledger service call (the low-stock and recent-transaction grids are entity grids since SCRUM-1058).</summary>
public sealed class InventoryOperations(PEMSDbContext context) : IInventoryOperations
{
    public async Task<List<InventorySummaryRow>> SummaryAsync()
        => [new InventorySummaryRow(
            await context.MaterialItems.CountAsync(x => x.IsActive),
            await context.MaterialItems.CountAsync(x => x.IsActive && x.IsStockItem),
            await context.MaterialItems.CountAsync(x => x.IsActive && x.IsCritical),
            await context.MaterialStocks.CountAsync(x => x.IsActive && x.OnHandQuantity <= 0),
            await context.Warehouses.CountAsync(x => x.IsActive),
            await context.MaterialReservations.CountAsync(x => x.Status == "Active"),
            await context.StoreRequisitions.CountAsync(x => x.IsActive && x.Status != "Closed" && x.Status != "Rejected" && x.Status != "Cancelled"))];
}
