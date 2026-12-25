using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class InventoryTransactionConfiguration : IEntityTypeConfiguration<InventoryTransaction>
{
    public void Configure(EntityTypeBuilder<InventoryTransaction> builder)
    {
        builder.ToTable("InventoryTransactions");
        builder.HasKey(x => x.InventoryTransactionId);

        builder.Property(x => x.TransactionType).HasMaxLength(30).IsRequired();
        builder.Property(x => x.ReferenceType).HasMaxLength(30);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Property(x => x.Quantity).HasColumnType("decimal(18,3)");

        builder.Restrict(x => x.StoreRequisitionLine, x => x.MaterialReservation);
        builder.HasIndex(x => x.StoreRequisitionLineId);
        builder.HasIndex(x => x.MaterialReservationId);

        builder.Restrict(x => x.MaterialItem, x => x.Warehouse, x => x.StorageLocation, x => x.Uom, x => x.WorkOrder, x => x.Employee);

        // طبق «PEMS Operations Phase 2A» بخش ۹: پیوند اختیاری Nullable به ProductionBatch -
        // Restrict هم‌الگو با بقیه‌ی FKهای همین جدول؛ ایندکس برای Query موجودی بچ-آگاه (بخش ۱۲).
        builder.Restrict(x => x.ProductionBatch);

        builder.HasIndex(x => new { x.MaterialItemId, x.WarehouseId, x.TransactionDate });
        builder.HasIndex(x => x.ProductionBatchId);
    }
}
