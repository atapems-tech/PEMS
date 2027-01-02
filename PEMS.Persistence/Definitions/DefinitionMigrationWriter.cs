using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>On the machine of a developer, once the seeds are final: a publish writes what the definition differs in from the source as a migration file, which
/// the developer reads, names and commits. Switched on by the setting <see cref="Setting"/>, the folder <c>Migrations</c> of the source; empty: off.</summary>
public sealed partial class DefinitionMigrationWriter(PEMSDbContext db, string folder) : IDefinitionPublished
{
    public const string Setting = "Definitions:MigrationsFolder";

    [GeneratedRegex("[^A-Za-z0-9]+")]
    private static partial Regex NotInAName();

    public async Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        var own = await db.Definitions.AsNoTracking().Where(d => d.Kind == kind && d.Key == key && d.AppKey == appKey && d.PublishedVersionId != null)
            .Select(d => new ShippedDefinition(d.Kind, d.Key, d.AppKey, d.TitleJson, d.DescriptionJson, d.PublishedVersion!.PayloadJson)).FirstOrDefaultAsync(ct);
        if (own is null) return [];
        var place = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var source = ShippedDefinitionFiles.Envelopes(Path.Combine(Path.GetDirectoryName(place)!, "System"), kind);
        var before = source.FirstOrDefault(d => Str(d.Envelope["key"]) == key)?.Envelope;
        if (DefinitionMigration.Write(kind, key, before, ShippedDefinitionFiles.EnvelopeOf(own)) is not { } text) return [];
        Directory.CreateDirectory(place);
        await File.WriteAllTextAsync(Path.Combine(place, $"{FreeStamp(place)}_{NotInAName().Replace($"{kind}_{key}", "_")}.json"), text, new UTF8Encoding(false), ct);
        return [];
    }

    /// <summary>This second, or the next one no file has: two files of one time would have no order.</summary>
    private static string FreeStamp(string folder)
    {
        for (var at = Clock.UtcNow; ; at = at.AddSeconds(1))
            if (at.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) is var stamp && Directory.GetFiles(folder, stamp + "_*").Length == 0) return stamp;
    }
}
