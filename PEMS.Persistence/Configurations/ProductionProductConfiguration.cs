using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class ProductionProductConfiguration() : Mapping<ProductionProduct>(builder =>
{
    builder.Property(x => x.Code).IsRequired().HasMaxLength(64);
    builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
    builder.Length(100, x => x.Grade);
    builder.Property(x => x.Category).IsRequired().HasMaxLength(32).HasDefaultValue("FinishedGood");
    builder.Property(x => x.DefaultUnit).IsRequired().HasMaxLength(24).HasDefaultValue("EA");
    builder.Length(1000, x => x.Notes);
    builder.HasIndex(x => x.Code).IsUnique();
});
