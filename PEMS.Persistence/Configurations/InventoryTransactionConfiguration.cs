using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class InventoryTransactionConfiguration() : Mapping<InventoryTransaction>(builder =>
{
    builder.Length(30, x => x.TransactionType, x => x.ReferenceType);
    builder.Length(500, x => x.Reason);
    builder.Stored("decimal(18,3)", x => x.Quantity);

    builder.Restrict(x => x.StoreRequisitionLine, x => x.MaterialReservation);

    builder.Restrict(x => x.MaterialItem, x => x.Warehouse, x => x.StorageLocation, x => x.Uom, x => x.WorkOrder, x => x.Employee);

    // طبق «PEMS Operations Phase 2A» بخش ۹: پیوند اختیاری Nullable به ProductionBatch -
    // Restrict هم‌الگو با بقیه‌ی FKهای همین جدول؛ ایندکس برای Query موجودی بچ-آگاه (بخش ۱۲).
    builder.Restrict(x => x.ProductionBatch);

    builder.HasIndex(x => new { x.MaterialItemId, x.WarehouseId, x.TransactionDate });
});
