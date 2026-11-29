using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class ProductionRecipeConfiguration : IEntityTypeConfiguration<ProductionRecipe>
{
    public void Configure(EntityTypeBuilder<ProductionRecipe> b)
    {
        b.ToTable("ProductionRecipes");
        b.HasKey(x => x.ProductionRecipeId);
        b.Property(x => x.Code).HasMaxLength(64).IsRequired();
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.ProductCode).HasMaxLength(64);
        b.Property(x => x.ProductName).HasMaxLength(200);
        b.Property(x => x.ManufacturingMode).HasMaxLength(32).IsRequired();
        b.Property(x => x.BaseOutputQuantity).HasPrecision(18, 4);
        b.Property(x => x.BaseOutputUnit).HasMaxLength(32).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasIndex(x => new { x.Code, x.VersionNumber }).IsUnique();
        b.HasMany(x => x.Items).WithOne(x => x.ProductionRecipe).HasForeignKey(x => x.ProductionRecipeId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProductionRecipeItemConfiguration : IEntityTypeConfiguration<ProductionRecipeItem>
{
    public void Configure(EntityTypeBuilder<ProductionRecipeItem> b)
    {
        b.ToTable("ProductionRecipeItems");
        b.HasKey(x => x.ProductionRecipeItemId);
        b.Property(x => x.MaterialCode).HasMaxLength(64).IsRequired();
        b.Property(x => x.MaterialName).HasMaxLength(200).IsRequired();
        b.Property(x => x.ItemType).HasMaxLength(32).IsRequired();
        b.Property(x => x.StandardQuantityPerBase).HasPrecision(18, 4);
        b.Property(x => x.Unit).HasMaxLength(32).IsRequired();
        b.Property(x => x.ScrapAllowancePercent).HasPrecision(6, 2);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasIndex(x => new { x.ProductionRecipeId, x.SequenceNo });
    }
}
