using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Definitions;

/// <summary>Once, before the first production: every definition of the product is served as the product ships it, so a database of the development phase holds
/// what a new installation gets. The version that was served stays in the history, and the log names it. A definition someone made, and every change made
/// afterwards, is not touched.</summary>
public sealed class SeedStateStep() : ConversionStep("seed-state")
{
    protected override async Task<string> ConvertAsync(CancellationToken ct)
    {
        var rows = await Db.Definitions.Include(d => d.Versions)
            .Where(d => d.IsCustomized && d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null && d.ShippedVersionId != null).ToListAsync(ct);
        foreach (var def in rows)
        {
            var shipped = def.Versions.First(v => v.DefinitionVersionId == def.ShippedVersionId);
            foreach (var served in def.Versions.Where(v => v.DefinitionVersionId == def.PublishedVersionId && v != shipped))
            {
                (served.Status, served.RetiredAtUtc) = (DefinitionStatus.Retired, Clock.UtcNow);
                Log?.LogWarning("Conversion {Step}: {Kind} {Key} is served as shipped, version {Version} stays in the history", Name, def.Kind, def.Key, served.VersionNumber);
            }
            (shipped.Status, shipped.RetiredAtUtc) = (DefinitionStatus.Published, null);
            (def.PublishedVersionId, def.IsCustomized) = (shipped.DefinitionVersionId, false);
            (def.TitleJson, def.DescriptionJson) = (shipped.TitleJson ?? def.TitleJson, shipped.DescriptionJson);
            def.Revision++;
        }
        await SaveAsync(ct);
        return $"{rows.Count} definition(s) served as shipped.";
    }
}
