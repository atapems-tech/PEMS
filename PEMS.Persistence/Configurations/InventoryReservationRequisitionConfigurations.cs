using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WorkOrderMaterialConfiguration() : Mapping<WorkOrderMaterial>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.RequiredQuantity);
    builder.Property(x => x.SupplyCode).HasMaxLength(20).IsRequired().HasDefaultValue(WorkOrderMaterialSupplyCodes.Stock);

    builder.PartOf(x => x.WorkOrder);
    builder.Restrict(x => x.MaterialItem, x => x.Uom);

    builder.HasIndex(x => new { x.WorkOrderId, x.MaterialItemId }).IsUnique();
});
