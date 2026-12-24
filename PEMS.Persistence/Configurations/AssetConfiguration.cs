using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class AssetConfiguration : IEntityTypeConfiguration<Asset>
{
    public void Configure(EntityTypeBuilder<Asset> builder)
    {
        builder.Restrict(x => x.Equipment);

        builder.HasIndex(x => x.AssetNumber).IsUnique();
        builder.HasIndex(x => x.EquipmentId);
    }
}
