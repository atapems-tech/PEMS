using System.Globalization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Warehouse;

/// <summary>
/// SCRUM-656: what MaterialItemController read. SCRUM-1321 (W1-S): moved unchanged from MaterialItemOperations into the home of the warehouse functions (over MaterialItemReads,
/// the old MaterialItemService); the named queries of WarehouseFunctions.cs read through it.
/// </summary>
public sealed class MaterialItemPages(MaterialItemReads items)
{
    private const int ListLimit = 2000;

    public async Task<List<MaterialItemRow>> ListAsync(string? q = null, int? categoryId = null, bool lowStockOnly = false, bool criticalOnly = false)
        => (await items.GetListAsync(1, ListLimit, string.IsNullOrWhiteSpace(q) ? null : q.Trim(), categoryId, lowStockOnly, criticalOnly)).Items
            .Select(m => new MaterialItemRow(m.MaterialItemId, m.MaterialCode, m.Description, m.CategoryName ?? "", m.DisciplineName ?? "", m.UomCode ?? "", m.Manufacturer ?? "", m.VendorName ?? "",
                m.IsStockItem, m.IsCritical, m.IsActive, m.TotalOnHand, m.TotalAvailable, m.IsLowStock)).ToList();

    public async Task<List<MaterialItemDetailRow>> DetailAsync(int materialItemId)
    {
        var m = await items.GetDetailsAsync(materialItemId);
        if (m is null) return [];
        return [new MaterialItemDetailRow(m.MaterialItemId, m.MaterialCode, m.MaterialType ?? "", m.Description, m.LongDescription ?? "", m.CategoryName ?? "", m.DisciplineName ?? "", m.UomCode ?? "",
            m.Manufacturer ?? "", m.ManufacturerPartNumber ?? "", m.VendorName ?? "", m.Specification ?? "", m.Model ?? "", m.Size ?? "", m.MaterialGrade ?? "", m.IsStockItem, m.IsCritical, m.IsActive)];
    }

    public async Task<List<MaterialStockLineRow>> StocksAsync(int materialItemId)
        => (await items.GetDetailsAsync(materialItemId))?.Stocks
            .Select(s => new MaterialStockLineRow(s.MaterialStockId, s.WarehouseCode, s.StorageLocationCode ?? "", s.OnHandQuantity, s.ReservedQuantity, s.AvailableQuantity, s.MinimumQuantity, s.MaximumQuantity, s.ReorderPoint,
                s.IsOutOfStock ? "Out of stock" : s.IsLowStock ? "Low" : "OK")).ToList() ?? [];

    public async Task<List<InventoryTransactionRow>> TransactionsAsync(int materialItemId)
        => (await items.GetDetailsAsync(materialItemId))?.RecentTransactions
            .Select(t => new InventoryTransactionRow(t.InventoryTransactionId, t.TransactionDate, t.MaterialCode, t.TransactionType, t.WarehouseCode, t.Quantity,
                (t.ReferenceType ?? "-") + (t.ReferenceId.HasValue ? " " + t.ReferenceId.Value.ToString(CultureInfo.InvariantCulture) : ""), t.EmployeeName ?? "-", t.Reason ?? "-")).ToList() ?? [];

    public async Task<List<MaterialSourceImportRow>> ImportsAsync(int materialItemId)
        => (await items.GetDetailsAsync(materialItemId))?.SourceImports
            .Select(i => new MaterialSourceImportRow(i.MrsImportBatchId, i.SourceFileName, i.ImportDate, i.RawMrsNo ?? "", i.RawSupplier ?? "", i.RawPoNo ?? "")).ToList() ?? [];
}

/// <summary>One material of the Material Master list.</summary>
public sealed record MaterialItemRow(int MaterialItemId, string MaterialCode, string Description, string Category, string Discipline, string Uom, string Manufacturer, string Vendor,
    bool IsStockItem, bool IsCritical, bool IsActive, decimal TotalOnHand, decimal TotalAvailable, bool IsLowStock);

/// <summary>The head of one material (one row): everything the details page shows.</summary>
public sealed record MaterialItemDetailRow(int MaterialItemId, string MaterialCode, string MaterialType, string Description, string LongDescription, string Category, string Discipline, string Uom,
    string Manufacturer, string ManufacturerPartNumber, string Vendor, string Specification, string Model, string Size, string MaterialGrade, bool IsStockItem, bool IsCritical, bool IsActive);

/// <summary>One stock line of a material (per warehouse and location).</summary>
public sealed record MaterialStockLineRow(int MaterialStockId, string Warehouse, string Location, decimal OnHand, decimal Reserved, decimal Available, decimal? Minimum, decimal? Maximum, decimal? ReorderPoint, string Status);

/// <summary>An import batch that fed the material.</summary>
public sealed record MaterialSourceImportRow(int MrsImportBatchId, string SourceFile, DateTime ImportDate, string MrsNo, string Supplier, string PoNo);
