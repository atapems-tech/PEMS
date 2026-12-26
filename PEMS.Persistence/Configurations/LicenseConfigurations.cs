using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class LicenseSealRecordConfiguration() : Mapping<LicenseSealRecord>(builder =>
{
    builder.ToTable("LicenseSeal");
    builder.Property(x => x.LicenseSealRecordId).ValueGeneratedNever();
    builder.Property(x => x.Bundle).IsRequired();
});

public sealed class LicenseEventRecordConfiguration() : Mapping<LicenseEventRecord>(builder =>
{
    builder.ToTable("LicenseEvent");
    builder.Property(x => x.Seq).ValueGeneratedNever();   // the sequence belongs to the hash chain, not to the database
});
