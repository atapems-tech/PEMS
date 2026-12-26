using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class AssetConfiguration() : Mapping<Asset>(builder =>
{
    builder.Restrict(x => x.Equipment);

    builder.HasIndex(x => x.AssetNumber).IsUnique();
});
