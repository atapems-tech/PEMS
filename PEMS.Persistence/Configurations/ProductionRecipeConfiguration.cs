using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class ProductionRecipeConfiguration() : Mapping<ProductionRecipe>(b =>
{
    b.Length(64, x => x.Code, x => x.ProductCode);
    b.Length(200, x => x.Name, x => x.ProductName);
    b.Length(32, x => x.ManufacturingMode, x => x.BaseOutputUnit);
    b.Property(x => x.BaseOutputQuantity).HasPrecision(18, 4);
    b.Length(1000, x => x.Notes);
    b.HasIndex(x => new { x.Code, x.VersionNumber }).IsUnique();
    b.HasMany(x => x.Items).WithOne(x => x.ProductionRecipe).HasForeignKey(x => x.ProductionRecipeId).OnDelete(DeleteBehavior.Cascade);
});

public sealed class ProductionRecipeItemConfiguration() : Mapping<ProductionRecipeItem>(b =>
{
    b.Length(64, x => x.MaterialCode);
    b.Length(200, x => x.MaterialName);
    b.Length(32, x => x.ItemType, x => x.Unit);
    b.Property(x => x.StandardQuantityPerBase).HasPrecision(18, 4);
    b.Property(x => x.ScrapAllowancePercent).HasPrecision(6, 2);
    b.Length(500, x => x.Notes);
    b.HasIndex(x => new { x.ProductionRecipeId, x.SequenceNo });
});
