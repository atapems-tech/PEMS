using Microsoft.Extensions.DependencyInjection;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Seed;

/// <summary>
/// SCRUM-40: ensures every procurement document type has a numbering scheme, active with the default pattern
/// (owner decision 2026-10-27: procurement numbers are assigned automatically). It only adds missing rows; a scheme the
/// administrator edited or switched off is never touched.
/// </summary>
public static class NumberingSchemeSeeder
{
    /// <summary>SCRUM-1136: the rows are the reference-data definition reference-data/core/numbering-scheme.json (owner application), applied by ReferenceDataApplier.</summary>
    public static Task SeedAsync(IServiceProvider services)
        => PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyAsync(services.GetRequiredService<PEMSDbContext>(), "numbering-scheme");
}
