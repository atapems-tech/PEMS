using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>SCRUM-807, 814: the packages run on this installation; looked up by hash.</summary>
public sealed class AppliedPackageConfiguration() : Mapping<AppliedPackage>(builder =>
{
    builder.HasIndex(x => x.PackageHash);
    builder.Length(64, x => x.PackageHash);
    builder.Length(20, x => x.Kind);
    builder.Length(40, x => x.Version);
    builder.Length(1000, x => x.Summary);
    builder.Length(260, x => x.BackupPoint);
    builder.Length(200, x => x.AppliedBy);
});
