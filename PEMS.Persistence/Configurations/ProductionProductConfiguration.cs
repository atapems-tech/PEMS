using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class ProductionProductConfiguration : IEntityTypeConfiguration<ProductionProduct>
{
    public void Configure(EntityTypeBuilder<ProductionProduct> builder)
    {
        builder.ToTable("ProductionProducts");
        builder.HasKey(x => x.ProductionProductId);
        builder.Property(x => x.Code).IsRequired().HasMaxLength(64);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Grade).HasMaxLength(100);
        builder.Property(x => x.Category).IsRequired().HasMaxLength(32).HasDefaultValue("FinishedGood");
        builder.Property(x => x.DefaultUnit).IsRequired().HasMaxLength(24).HasDefaultValue("EA");
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.HasIndex(x => x.Code).IsUnique();
    }
}
