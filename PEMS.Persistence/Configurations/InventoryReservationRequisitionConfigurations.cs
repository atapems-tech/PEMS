using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class MaterialReservationConfiguration : IEntityTypeConfiguration<MaterialReservation>
{
    public void Configure(EntityTypeBuilder<MaterialReservation> builder)
    {
        builder.ToTable("MaterialReservations");
        builder.HasKey(x => x.MaterialReservationId);

        builder.Property(x => x.Status).HasMaxLength(30).IsRequired();
        builder.Property(x => x.Quantity).HasColumnType("decimal(18,3)");
        builder.Property(x => x.IssuedQuantity).HasColumnType("decimal(18,3)");
        builder.Restrict(x => x.StoreRequisitionLine);
        builder.HasIndex(x => x.StoreRequisitionLineId);

        builder.Restrict(x => x.MaterialItem, x => x.Warehouse, x => x.WorkOrder, x => x.MaintenancePlan, x => x.StoreRequisition, x => x.ReservedBy);

        builder.HasIndex(x => new { x.MaterialItemId, x.Status });
    }
}

public class StoreRequisitionConfiguration : IEntityTypeConfiguration<StoreRequisition>
{
    public void Configure(EntityTypeBuilder<StoreRequisition> builder)
    {
        builder.ToTable("StoreRequisitions");
        builder.HasKey(x => x.StoreRequisitionId);

        builder.Property(x => x.RequisitionNumber).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(30).IsRequired();

        builder.HasIndex(x => x.RequisitionNumber).IsUnique();

        builder.Restrict(x => x.Warehouse, x => x.WorkOrder, x => x.RequestedBy, x => x.ApprovedBy);
    }
}

public class StoreRequisitionLineConfiguration : IEntityTypeConfiguration<StoreRequisitionLine>
{
    public void Configure(EntityTypeBuilder<StoreRequisitionLine> builder)
    {
        builder.ToTable("StoreRequisitionLines");
        builder.HasKey(x => x.StoreRequisitionLineId);

        builder.Property(x => x.RequestedQuantity).HasColumnType("decimal(18,3)");
        builder.Property(x => x.ApprovedQuantity).HasColumnType("decimal(18,3)");
        builder.Property(x => x.IssuedQuantity).HasColumnType("decimal(18,3)");

        builder.HasOne(x => x.StoreRequisition).WithMany(x => x.Lines).HasForeignKey(x => x.StoreRequisitionId).OnDelete(DeleteBehavior.Cascade);
        builder.Restrict(x => x.MaterialItem, x => x.Uom);
        // SCRUM-472: NoAction in the database (a cascade/set-null would give SQL Server two paths from WorkOrders);
        // removing a work-order material line that a requisition already supplies is refused in WorkOrderChildService.
        builder.HasOne(x => x.WorkOrderMaterial).WithMany().HasForeignKey(x => x.WorkOrderMaterialId).OnDelete(DeleteBehavior.ClientSetNull);
        builder.HasIndex(x => x.WorkOrderMaterialId);
    }
}

public class StoreRequisitionStatusHistoryConfiguration : IEntityTypeConfiguration<StoreRequisitionStatusHistory>
{
    public void Configure(EntityTypeBuilder<StoreRequisitionStatusHistory> builder)
    {
        builder.ToTable("StoreRequisitionStatusHistories");
        builder.HasKey(x => x.StoreRequisitionStatusHistoryId);

        builder.Property(x => x.FromStatus).HasMaxLength(30).IsRequired();
        builder.Property(x => x.ToStatus).HasMaxLength(30).IsRequired();
        builder.Property(x => x.RequestKey).HasMaxLength(64);
        builder.HasIndex(x => new { x.StoreRequisitionId, x.RequestKey }).IsUnique().HasFilter("[RequestKey] IS NOT NULL");

        builder.HasOne(x => x.StoreRequisition).WithMany().HasForeignKey(x => x.StoreRequisitionId).OnDelete(DeleteBehavior.Cascade);
        builder.Restrict(x => x.ChangedBy);
    }
}

public class WorkOrderMaterialConfiguration : IEntityTypeConfiguration<WorkOrderMaterial>
{
    public void Configure(EntityTypeBuilder<WorkOrderMaterial> builder)
    {
        builder.ToTable("WorkOrderMaterials");
        builder.HasKey(x => x.WorkOrderMaterialId);

        builder.Property(x => x.RequiredQuantity).HasColumnType("decimal(18,3)");
        builder.Property(x => x.SupplyCode).HasMaxLength(20).IsRequired().HasDefaultValue(WorkOrderMaterialSupplyCodes.Stock);

        builder.HasOne(x => x.WorkOrder).WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Restrict(x => x.MaterialItem, x => x.Uom);

        builder.HasIndex(x => new { x.WorkOrderId, x.MaterialItemId }).IsUnique();
    }
}
