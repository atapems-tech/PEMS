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

public sealed class MaterialItemConfiguration() : Mapping<MaterialItem>(builder =>
{
    builder.Length(100, x => x.MaterialCode);

    // Description has no limit, as the other free texts of this entity: the former 500 characters were no business rule, and real descriptions of the
    // material requisitions pass 540.
    builder.Property(x => x.Description).IsRequired();

    builder.HasIndex(x => x.MaterialCode).IsUnique();

    builder.Restrict(x => x.Category, x => x.Discipline, x => x.Uom, x => x.Vendor);
});
