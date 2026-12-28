using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class MaterialCategoryConfiguration() : Mapping<MaterialCategory>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();

    builder.HasOne(x => x.Parent)
        .WithMany(x => x.Children)
        .HasForeignKey(x => x.ParentCategoryId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class MaterialUOMConfiguration() : Mapping<MaterialUOM>(builder =>
{
    builder.Length(20, x => x.Code);
    builder.Length(100, x => x.Name);
    builder.Stored("decimal(18,6)", x => x.ConversionFactor);

    builder.HasIndex(x => x.Code).IsUnique();
});
