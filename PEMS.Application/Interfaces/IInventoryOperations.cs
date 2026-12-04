namespace PEMS.Application.Interfaces;

/// <summary>The totals of the inventory dashboard (one row).</summary>
public sealed record InventorySummaryRow(int Materials, int StockItems, int Critical, int OutOfStock, int Warehouses, int Reservations, int PendingRequisitions);

/// <summary>One inventory transaction line (the material item transactions; the ledger page is an entity grid since SCRUM-1058).</summary>
public sealed record InventoryTransactionRow(int InventoryTransactionId, DateTime Date, string Material, string Type, string Warehouse, decimal Quantity, string Reference, string By, string Reason);

/// <summary>
/// The inventory dashboard totals as a read operation (SCRUM-652, 654; the low-stock, recent-transaction and ledger grids are entity grids since SCRUM-1058). The module has no permission row of its own; like the old controllers
/// they stand on MaterialItem.View (owner decision D-OPEN-02 of P0-09).
/// </summary>
public interface IInventoryOperations
{
    [PEMS.Application.Common.PemsOperation("Inventory", "Summary", "MaterialItem.View")]
    Task<List<InventorySummaryRow>> SummaryAsync();
}
