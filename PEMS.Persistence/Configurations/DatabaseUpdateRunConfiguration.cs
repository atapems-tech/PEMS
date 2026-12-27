using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class DatabaseUpdateRunConfiguration() : Mapping<DatabaseUpdateRun>(builder =>
{
    builder.HasIndex(x => x.StartedAtUtc)
        .HasDatabaseName("IX_DatabaseUpdateRuns_StartedAtUtc");
});
