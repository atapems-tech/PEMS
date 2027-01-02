using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Migration;
using PEMS.Domain.Entities;
using PEMS.Licensing;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Services;

/// <summary>The migrator center operations; see <see cref="IMigratorCenter"/>. A package is read through the one
/// service of definition packages (<see cref="IDefinitionPackages"/>), and the definitions a package carries, of any kind, are imported as drafts into the
/// runner's open change set, so they go through the same check and admin publish as an edit made on this site. The steps that are not definitions keep their
/// path: the schema update (with its backup) of an install or update, and the data sets of a feed.</summary>
public sealed class MigratorCenter(PEMSDbContext db, ILogger<MigratorCenter> log, PackageFeedApplier feeds,
    IDatabaseUpdateService updates, IDefinitionPackages packages, LicenseManager licence) : IMigratorCenter
{
    public async Task<MigratorResult> InspectAsync(byte[] package, string actor)
    {
        var read = packages.Read(package);
        if (!read.Ok || read.Package is not { } content)
        {
            var problem = read.Problem ?? PackageText.Of("migrator.fileNotMigratorPackageZip");
            log.LogWarning("Migrator inspect by {Actor} refused a package: {Reason}", actor, problem.En);
            return Refused(problem);
        }
        var list = content.List;
        var plan = await PlanAsync(content);
        log.LogInformation("Migrator inspect by {Actor}: {Action} package {Hash}", actor, plan.Action, content.Hash[..12]);
        var refused = plan.Action == PackageAction.Refused;
        List<TranslatableText> lines =
        [
            refused ? DefaultTexts.Format("migrator.refused", plan.Reason) : ActionText(plan.Action),
            .. refused ? [] : new[] { plan.Reason },
            .. content.IsSigned ? [] : new[] { DefaultTexts.Text("migrator.ownPackage") },
            DefaultTexts.Format("migrator.package", list.Product, content.Files.Count, read.Definitions.Count),
            .. list.DataSets.Select(d => DefaultTexts.Format("migrator.dataSet", d.Entity, d.Rows, d.Mode)),
            .. read.Definitions.Count > 0 && !refused ? new[] { DefaultTexts.Text("migrator.draftsNote") } : [],
        ];
        return Told(!refused, Joined(" ", lines));
    }

    /// <summary>The text of a package action (migrator.action.*), empty for an action with none.</summary>
    private static TranslatableText ActionText(PackageAction action)
        => DefaultTexts.Find("migrator.action." + action.ToString().ToLowerInvariant()) ?? TranslatableText.Empty;

    private static MigratorResult Told(bool succeeded, TranslatableText text) => new(succeeded, DefaultTexts.In(text, "en"), DefaultTexts.In(text, "fa"));

    private async Task<PackagePlan> PlanAsync(PackageContent package)
    {
        var empty = !await db.Definitions.AsNoTracking().AnyAsync();
        return MigrationPackage.Detect(package, new DatabaseState(empty, DefinitionPackages.ProductVersion, await AppliedHashesAsync()));
    }

    private async Task<HashSet<string>> AppliedHashesAsync()
        => (await db.AppliedPackages.AsNoTracking().Where(p => p.Succeeded).Select(p => p.PackageHash).Distinct().ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task<MigratorResult> RunAsync(byte[] package, bool confirm, string actor)
    {
        if (!confirm) return Refused(PackageText.Of("migrator.confirmRun"));
        var read = packages.Read(package);
        if (!read.Ok || read.Package is not { } content)
        {
            var problem = read.Problem ?? PackageText.Of("migrator.fileNotMigratorPackageZip");
            log.LogWarning("Migrator run by {Actor} refused a package: {Reason}", actor, problem.En);
            return Refused(problem);
        }
        var plan = await PlanAsync(content);
        if (plan.Action == PackageAction.Refused) return Told(false, DefaultTexts.Format("migrator.refused", plan.Reason));
        if (content is { IsSigned: true, List: { Free: not true, BuildDate: { } built } }
            && !await licence.IsBuildEntitledAsync(new DateTimeOffset(built, TimeOnly.MinValue, TimeSpan.Zero)))
            return Told(false, DefaultTexts.Format("update.fault.Licence", built.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        if (content.IsSigned && await HasOtherDraftsAsync(read.Definitions, actor)) return Told(false, DefaultTexts.Text("migrator.otherDrafts"));

        string? backup = null;
        try
        {
            var first = await ApplyPlanAsync(plan.Action, content, actor);
            backup = first.Backup;
            if (!first.Ok) return await RecordAsync(content, actor, backup, false, first.Summary);
            if (read.Definitions.Count == 0) return await RecordAsync(content, actor, backup, true, first.Summary);
            // The definitions of any package become drafts in the runner's open change set; the check and the admin publish follow
            var imported = await packages.ImportAsync(read, actor);
            return await RecordAsync(content, actor, backup, imported.Ok, Joined(" ", [first.Summary, DefinitionPackages.Text(imported.Message)]));
        }
        catch (Exception e)
        {
            log.LogError(e, "Migrator run by {Actor} of package {Hash} failed", actor, content.Hash[..12]);
            return await RecordAsync(content, actor, backup, false, DefaultTexts.Text("migrator.runFailed"));
        }
    }

    /// <summary>Whether the open change set of the runner holds drafts that are not of this package. A package of the supplier has its set alone, so undoing the
    /// set takes back the whole package and nothing else.</summary>
    private async Task<bool> HasOtherDraftsAsync(IReadOnlyList<DefinitionPackageItem> items, string actor)
    {
        if (items.Count == 0 || !db.Database.IsSqlServer()) return false;
        var open = (await ChangeSetTables.ListAsync(db, ChangeSetStatus.Open, actor, CancellationToken.None)).FirstOrDefault(s => s.Items > 0);
        return open is not null && (await ChangeSetTables.ItemsAsync(db, open.Id, CancellationToken.None)).Any(d => !items.Any(i => i.Kind == d.Kind && i.Key == d.Key));
    }

    /// <summary>What a package does before its definitions: nothing, its data, or the schema.</summary>
    private async Task<(bool Ok, TranslatableText Summary, string? Backup)> ApplyPlanAsync(PackageAction action, PackageContent package, string actor)
    {
        switch (action)
        {
            case PackageAction.Import:
                return (true, TranslatableText.Empty, null);
            case PackageAction.Feed or PackageAction.Refeed:
                var fed = await feeds.ApplyAsync(package, ["SystemAdmin"]);
                return (fed.Ok, fed.Ok && action == PackageAction.Refeed ? DefaultTexts.Format("package.fedAgain", fed.Summary) : fed.Summary, null);
            default:   // install and update: the update service takes the backup and stops when it fails
                var applied = await updates.ApplyAsync("Admin", actor);
                return (applied.Succeeded, applied.Message, applied.BackupFile);
        }
    }

    private static MigratorResult Refused(PackageText why) => new(false, why.En, why.Fa);

    private async Task<MigratorResult> RecordAsync(PackageContent package, string actor, string? backup, bool succeeded, TranslatableText text)
    {
        var told = Told(succeeded, text);
        db.AppliedPackages.Add(new AppliedPackage
        {
            PackageHash = package.Hash, Kind = package.List.Kind.ToString().ToLowerInvariant(), Version = package.List.Product, Succeeded = succeeded,
            Summary = told.Message.Length > 1000 ? told.Message[..1000] : told.Message, BackupPoint = backup, AppliedBy = actor, AppliedAtUtc = Clock.UtcNow,
        });
        await db.SaveChangesAsync();
        log.LogInformation("Migrator run by {Actor}: package {Hash} {Result}", actor, package.Hash[..12], succeeded ? "applied" : "failed");
        return told;
    }
}
