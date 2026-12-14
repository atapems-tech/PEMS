using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Warehouse;

/// <summary>SCRUM-652, 654: what InventoryController and InventoryTransactionController read, as operations; the same counts (SCRUM-1321, W1-S: moved unchanged from InventoryOperations; the named query warehouse.inventory-summary reads it) and the same ledger service call (the low-stock and recent-transaction grids are entity grids since SCRUM-1058).</summary>
public sealed class InventorySummary(PEMSDbContext context)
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

/// <summary>The totals of the inventory dashboard (one row).</summary>
public sealed record InventorySummaryRow(int Materials, int StockItems, int Critical, int OutOfStock, int Warehouses, int Reservations, int PendingRequisitions);

/// <summary>One inventory transaction line (the material item transactions; the ledger page is an entity grid since SCRUM-1058).</summary>
public sealed record InventoryTransactionRow(int InventoryTransactionId, DateTime Date, string Material, string Type, string Warehouse, decimal Quantity, string Reference, string By, string Reason);
