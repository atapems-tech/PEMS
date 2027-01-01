using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>The migration files of the definitions (<see cref="DefinitionMigration"/>): the folder they stand in, and which of them a database had. Each one is
/// recorded as an <see cref="AppliedPackage"/> of kind <see cref="Kind"/>, its name as the summary and its checksum as the hash. Order of a start: the
/// migrations of the tables, the steps in code (<see cref="ConversionStep"/>), then these files with the seeds; each by name.</summary>
public static class DefinitionMigrations
{
    public const string Kind = "migration";

    /// <summary>The folder beside the seeds: in the source, and next to the program.</summary>
    public static string FolderOf(string seeds)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(seeds));
        return Path.Combine(Path.GetDirectoryName(folder) ?? folder, Path.GetFileName(folder) == "System" ? "Migrations" : "definitions-migrations");
    }

    public static IReadOnlyList<string> Files(string seeds)
        => FolderOf(seeds) is var folder && Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal).ToList() : [];

    public static IReadOnlyList<DefinitionMigration> Of(string seeds)
        => Files(seeds).Select(f => DefinitionMigration.Read(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f, Encoding.UTF8))).ToList();

    /// <summary>The files this database had: name and checksum.</summary>
    public static Task<Dictionary<string, string>> RanAsync(PEMSDbContext db, CancellationToken ct = default)
        => db.AppliedPackages.AsNoTracking().Where(p => p.Kind == Kind && p.Succeeded && p.Summary != null).ToDictionaryAsync(p => p.Summary!, p => p.PackageHash, ct);

    public static async Task RecordAsync(PEMSDbContext db, IReadOnlyList<DefinitionMigration> files, ILogger? log, CancellationToken ct = default)
    {
        if (files.Count == 0) return;
        var ran = await RanAsync(db, ct);
        foreach (var file in files.Where(f => !ran.ContainsKey(f.Name)))
        {
            db.AppliedPackages.Add(new AppliedPackage { Kind = Kind, PackageHash = file.Checksum, Summary = file.Name, Succeeded = true, AppliedBy = "system" });
            log?.LogInformation("Migration {File}: {Count} change(s) of the definitions.", file.Name, file.Lines.Count);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The package this database gets. A file that was changed after it ran here is told and never runs again: then the definitions are those it was
    /// shipped last, with only the files it did not have.</summary>
    public static async Task<IReadOnlyList<ShippedDefinition>> PackageAsync(PEMSDbContext db, IReadOnlyList<DefinitionMigration> files,
        IReadOnlyList<ShippedDefinition> package, ILogger? log, CancellationToken ct = default)
    {
        if (files.Count == 0) return package;
        var ran = await RanAsync(db, ct);
        var changed = files.Where(f => ran.TryGetValue(f.Name, out var checksum) && checksum != f.Checksum).ToList();
        if (changed.Count == 0) return package;
        foreach (var file in changed)
            log?.LogError("The migration {File} was changed after it ran here. It does not run again; a correction is a new file.", file.Name);

        var stored = await db.Definitions.AsNoTracking().Where(d => d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null)
            .SelectMany(d => d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId),
                (d, v) => new ShippedDefinition(d.Kind, d.Key, d.AppKey, v.TitleJson ?? d.TitleJson, v.DescriptionJson, v.PayloadJson)).ToListAsync(ct);
        var definitions = stored.ToDictionary(d => (d.AppKey, d.Kind, d.Key), d => new SeedDefinition("", ShippedDefinitionFiles.EnvelopeOf(d)));
        foreach (var file in files.Where(f => !ran.ContainsKey(f.Name))) file.Apply(definitions);
        foreach (var d in package) definitions.TryAdd((d.AppKey, d.Kind, d.Key), new("", ShippedDefinitionFiles.EnvelopeOf(d)));
        return definitions.Values.Select(d => ShippedDefinitionFiles.Shipped(d.Envelope)).OfType<ShippedDefinition>().ToList();
    }
}
