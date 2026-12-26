using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class MaterialReservationConfiguration() : Mapping<MaterialReservation>(builder =>
{
    builder.Length(30, x => x.Status);
    builder.Stored("decimal(18,3)", x => x.Quantity, x => x.IssuedQuantity);
    builder.Restrict(x => x.StoreRequisitionLine);

    builder.Restrict(x => x.MaterialItem, x => x.Warehouse, x => x.WorkOrder, x => x.MaintenancePlan, x => x.StoreRequisition, x => x.ReservedBy);

    builder.HasIndex(x => new { x.MaterialItemId, x.Status });
});

public sealed class StoreRequisitionConfiguration() : Mapping<StoreRequisition>(builder =>
{
    builder.Length(50, x => x.RequisitionNumber);
    builder.Length(30, x => x.Status);

    builder.HasIndex(x => x.RequisitionNumber).IsUnique();

    builder.Restrict(x => x.Warehouse, x => x.WorkOrder, x => x.RequestedBy, x => x.ApprovedBy);
});

public sealed class StoreRequisitionLineConfiguration() : Mapping<StoreRequisitionLine>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.RequestedQuantity, x => x.ApprovedQuantity, x => x.IssuedQuantity);

    builder.PartOf(x => x.StoreRequisition, x => x.Lines);
    builder.Restrict(x => x.MaterialItem, x => x.Uom);
    // SCRUM-472: NoAction in the database (a cascade/set-null would give SQL Server two paths from WorkOrders);
    // removing a work-order material line that a requisition already supplies is refused in WorkOrderChildService.
    builder.HasOne(x => x.WorkOrderMaterial).WithMany().HasForeignKey(x => x.WorkOrderMaterialId).OnDelete(DeleteBehavior.ClientSetNull);
});

public sealed class WorkOrderMaterialConfiguration() : Mapping<WorkOrderMaterial>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.RequiredQuantity);
    builder.Property(x => x.SupplyCode).HasMaxLength(20).IsRequired().HasDefaultValue(WorkOrderMaterialSupplyCodes.Stock);

    builder.PartOf(x => x.WorkOrder);
    builder.Restrict(x => x.MaterialItem, x => x.Uom);

    builder.HasIndex(x => new { x.WorkOrderId, x.MaterialItemId }).IsUnique();
});
