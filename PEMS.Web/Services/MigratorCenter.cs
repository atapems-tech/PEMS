using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Migration;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Services;

/// <summary>
/// The migrator center operations (SCRUM-582); see <see cref="IMigratorCenter"/>. SCRUM-1272 (decision 9 of the redesign): a package is read through the
/// one service of definition packages
/// (<see cref="IDefinitionPackages"/>), and the definitions a package carries, of any kind, are imported as drafts into the runner's open change set, so
/// they go through the same check and admin publish as an edit made on this site. The steps that are not definitions keep their path: the schema update
/// (with its backup) of an install or update, and the data sets of a feed.
/// </summary>
public sealed class MigratorCenter(PEMSDbContext db, ILogger<MigratorCenter> log, PackageFeedApplier feeds, IDefinitionShipper shipper,
    IDatabaseUpdateService updates, IDefinitionPackages packages, TimeProvider? clock = null) : IMigratorCenter
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    public async Task<MigratorResult> InspectAsync(byte[] package, string actor)
    {
        var read = packages.Read(package);
        if (!read.Ok || read.Manifest is null)
        {
            var problem = read.Problem ?? new PackageText("The file is not a migrator package (.zip).", "این فایل بستهٔ مهاجرت (‎.zip) نیست.");
            log.LogWarning("Migrator inspect by {Actor} refused a package: {Reason}", actor, problem.En);
            return new(false, problem.En, problem.Fa);
        }
        var manifest = read.Manifest;
        var hash = read.PackageHash!;
        var plan = await PlanAsync(manifest, hash);
        var lines = new List<string> { $"{plan.Action}: {plan.Reason}",
            $"Package {manifest.Kind} to version {manifest.ToVersion}, {read.Files.Count} files, {read.Definitions.Count} definitions." };
        lines.AddRange(manifest.DataSets.Select(d => $"Data set {d.Entity}: {d.Rows} rows, mode {d.Mode}."));
        var en = string.Join(" ", lines);
        // SCRUM-1279: the texts are in default-texts.json; the Persian summary is followed by the English details of the package
        var fa = plan.Action == PackageAction.Refused
            ? Fa(DefaultTexts.Format("migrator.refused", plan.Reason))
            : $"{Fa(DefaultTexts.Format("migrator.summary", ActionText(plan.Action), read.Files.Count, read.Definitions.Count))} {en}";
        if (read.Definitions.Count > 0 && plan.Action != PackageAction.Refused)
        {
            var note = DefaultTexts.Text("migrator.draftsNote");
            en += " " + DefaultTexts.In(note, "en");
            fa += " " + Fa(note);
        }
        log.LogInformation("Migrator inspect by {Actor}: {Action} package {Hash}", actor, plan.Action, hash[..12]);
        return new(plan.Action != PackageAction.Refused, en, fa);
    }

    /// <summary>The text of a package action (migrator.action.*), empty for an action with none.</summary>
    private static TranslatableText ActionText(PackageAction action)
        => DefaultTexts.Find("migrator.action." + action.ToString().ToLowerInvariant()) ?? TranslatableText.Empty;

    private static string Fa(TranslatableText text) => DefaultTexts.In(text, "fa");

    private async Task<PackagePlan> PlanAsync(PackageManifest manifest, string hash)
    {
        var empty = !await db.Definitions.AsNoTracking().AnyAsync();
        return MigrationPackage.Detect(manifest, hash, new DatabaseState(empty, DefinitionPackages.ProductVersion, null, await AppliedHashesAsync()));
    }

    private async Task<HashSet<string>> AppliedHashesAsync()
        => (await db.AppliedPackages.AsNoTracking().Where(p => p.Succeeded).Select(p => p.PackageHash).Distinct().ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task<MigratorResult> RunAsync(byte[] package, bool confirm, string actor)
    {
        if (!confirm) return new(false, "Confirm the run: it changes the database.", "اجرا را تأیید کنید: پایگاه داده را تغییر می‌دهد.");
        var read = packages.Read(package);
        if (!read.Ok || read.Manifest is null)
        {
            var problem = read.Problem ?? new PackageText("The file is not a migrator package (.zip).", "این فایل بستهٔ مهاجرت (‎.zip) نیست.");
            log.LogWarning("Migrator run by {Actor} refused a package: {Reason}", actor, problem.En);
            return new(false, problem.En, problem.Fa);
        }
        var manifest = read.Manifest;
        var files = read.Files;
        var hash = read.PackageHash!;
        var plan = await PlanAsync(manifest, hash);
        if (plan.Action == PackageAction.Refused)
        {
            var refused = DefaultTexts.Format("migrator.refused", plan.Reason);
            return new(false, DefaultTexts.In(refused, "en"), Fa(refused));
        }

        string? backup = null;
        try
        {
            var first = await ApplyPlanAsync(plan.Action, manifest, files, actor);
            backup = first.Backup;
            if (!first.Ok) return await RecordAsync(hash, manifest, actor, backup, false, first.Summary);
            string en = first.Summary, fa = first.Summary;
            if (read.Definitions.Count > 0)
            {
                // SCRUM-1272: the definitions of any package become drafts in the runner's open change set (before, they were shipped and published at
                // once); the check and the admin publish follow
                var imported = await packages.ImportAsync(read, actor);
                if (!imported.Ok) return await RecordAsync(hash, manifest, actor, backup, false, Join(en, imported.Message.En), Join(fa, imported.Message.Fa));
                en = Join(en, imported.Message.En);
                fa = Join(fa, imported.Message.Fa);
            }
            var converted = await shipper.UpgradeStoredAsync();   // SCRUM-1217: customer definitions get settings and inputs
            if (converted > 0)
            {
                var done = DefaultTexts.Format("migrator.converted", converted);
                en = Join(en, DefaultTexts.In(done, "en"));
                fa = Join(fa, Fa(done));
            }
            return await RecordAsync(hash, manifest, actor, backup, true, en, fa);
        }
        catch (Exception e)
        {
            log.LogError(e, "Migrator run by {Actor} of package {Hash} failed", actor, hash[..12]);
            return await RecordAsync(hash, manifest, actor, backup, false,
                "The run failed and was stopped: " + e.Message, "اجرا شکست خورد و متوقف شد: " + e.Message);
        }
    }

    /// <summary>What a package does before its definitions: nothing, its data, or the schema.</summary>
    private async Task<(bool Ok, string Summary, string? Backup)> ApplyPlanAsync(PackageAction action, PackageManifest manifest,
        IReadOnlyDictionary<string, byte[]> files, string actor)
    {
        switch (action)
        {
            case PackageAction.Import:
                return (true, "", null);
            case PackageAction.Feed or PackageAction.Refeed:
                var fed = await feeds.ApplyAsync(manifest, files, ["SystemAdmin"]);
                return fed.Ok ? (true, (action == PackageAction.Refeed ? "Refeed: " : "") + fed.Summary, null) : (false, fed.Error ?? fed.Summary, null);
            default:   // install and update: the update service takes the backup and stops when it fails
                var applied = await updates.ApplyAsync("Admin", actor);
                return (applied.Succeeded, applied.Message, applied.BackupFile);
        }
    }

    private static string Join(string first, string next) => string.IsNullOrEmpty(first) ? next : $"{first} {next}";

    private async Task<MigratorResult> RecordAsync(string hash, PackageManifest manifest, string actor, string? backup, bool succeeded,
        string summary, string? summaryFa = null)
    {
        db.AppliedPackages.Add(new AppliedPackage
        {
            PackageHash = hash, Kind = manifest.Kind.ToString().ToLowerInvariant(), Version = manifest.ToVersion, Succeeded = succeeded,
            Summary = summary.Length > 1000 ? summary[..1000] : summary, BackupPoint = backup, AppliedBy = actor, AppliedAtUtc = _clock.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync();
        log.LogInformation("Migrator run by {Actor}: package {Hash} {Result}", actor, hash[..12], succeeded ? "applied" : "failed");
        return new(succeeded, summary, summaryFa);
    }
}
