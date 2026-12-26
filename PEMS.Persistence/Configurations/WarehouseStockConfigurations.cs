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

public sealed class MaterialStockConfiguration() : Mapping<MaterialStock>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.OnHandQuantity, x => x.ReservedQuantity, x => x.MinimumQuantity, x => x.MaximumQuantity);
    builder.Stored("decimal(18,3)", x => x.ReorderPoint, x => x.ReorderQuantity);

    builder.Restrict(x => x.MaterialItem, x => x.Warehouse, x => x.StorageLocation);

    builder.HasIndex(x => new { x.MaterialItemId, x.WarehouseId, x.StorageLocationId }).IsUnique();

    // Phase 2 / P4: کلید کسب‌وکار (متریال، انبار، محل) برای محل NULL («موجودی بدون محل») تا اینجا هیچ یکتایی نداشت - EF برای ایندکس یکتای
    // ستون Nullable خودکار Filter «IS NOT NULL» می‌گذارد. دو دریافت هم‌زمانِ اول می‌توانستند دو ردیف NULL-location بسازند و
    // رزرو/تحویل روی ردیف دلخواه برود. این ایندکس فقط یک ایندکس است (ستون/Entity تغییر نمی‌کند، پس کد روی Schema بدون این Migration هم کار می‌کند).
    builder.HasIndex(x => new { x.MaterialItemId, x.WarehouseId })
        .IsUnique()
        .HasFilter("[StorageLocationId] IS NULL")
        .HasDatabaseName("UX_MaterialStocks_Item_Warehouse_NoLocation");
});
