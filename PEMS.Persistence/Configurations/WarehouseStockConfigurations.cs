using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WarehouseConfiguration() : Mapping<Warehouse>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class StorageLocationConfiguration() : Mapping<StorageLocation>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.RowOf(x => x.Warehouse, x => x.Locations);

    builder.HasOne(x => x.Parent)
        .WithMany(x => x.Children)
        .HasForeignKey(x => x.ParentLocationId)
        .OnDelete(DeleteBehavior.Restrict);

    builder.HasIndex(x => new { x.WarehouseId, x.Code }).IsUnique();
});
