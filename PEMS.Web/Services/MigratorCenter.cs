using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Migration;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Web.Services;

/// <summary>
/// The migrator center operations (SCRUM-582); see <see cref="IMigratorCenter"/>. SCRUM-1272 (decision 9 of the redesign): a package is read through the one service of definition packages
/// (<see cref="IDefinitionPackages"/>), and the definitions a package carries, of any kind, are imported as drafts into the runner's open change set, so they go through the same check and admin
/// publish as an edit made on this site. The steps that are not definitions keep their path: the schema update (with its backup) of an install or update, and the data sets of a feed.
/// </summary>
public sealed class MigratorCenter(PEMSDbContext db, ILogger<MigratorCenter> log, PackageFeedApplier feeds, IDefinitionShipper shipper, IDatabaseUpdateService updates, IDefinitionPackages packages) : IMigratorCenter
{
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
        var lines = new List<string> { $"{plan.Action}: {plan.Reason}", $"Package {manifest.Kind} to version {manifest.ToVersion}, {read.Files.Count} files, {read.Definitions.Count} definitions." };
        lines.AddRange(manifest.DataSets.Select(d => $"Data set {d.Entity}: {d.Rows} rows, mode {d.Mode}."));
        var en = string.Join(" ", lines);
        var fa = plan.Action == PackageAction.Refused ? $"بسته اجرا نمی‌شود: {plan.Reason}" : $"{FaAction(plan.Action)} {read.Files.Count} فایل، {read.Definitions.Count} تعریف. {en}";
        if (read.Definitions.Count > 0 && plan.Action != PackageAction.Refused)
        {
            en += " Its definitions become drafts in your open change set; nothing is published until the set is checked and published.";
            fa += " تعریف‌های آن پیش‌نویس‌هایی در بستهٔ تغییر باز شما می‌شوند؛ تا بسته بررسی و منتشر نشود چیزی منتشر نمی‌شود.";
        }
        log.LogInformation("Migrator inspect by {Actor}: {Action} package {Hash}", actor, plan.Action, hash[..12]);
        return new(plan.Action != PackageAction.Refused, en, fa);
    }

    private static string FaAction(PackageAction action) => action switch
    {
        PackageAction.Install => "نصب نخست.",
        PackageAction.Update => "به‌روزرسانی.",
        PackageAction.Feed => "تغذیهٔ داده.",
        PackageAction.Refeed => "تغذیهٔ دوباره (چیزی که هست تغییر نمی‌کند).",
        PackageAction.Import => "ورود تعریف‌ها به‌صورت پیش‌نویس.",
        _ => "",
    };

    private async Task<PackagePlan> PlanAsync(PackageManifest manifest, string hash)
    {
        var empty = !await db.Definitions.AsNoTracking().AnyAsync();
        return MigrationPackage.Detect(manifest, hash, new DatabaseState(empty, DefinitionPackages.ProductVersion, null, await AppliedHashesAsync()));
    }

    private async Task<HashSet<string>> AppliedHashesAsync()
        => (await db.AppliedPackages.AsNoTracking().Where(p => p.Succeeded).Select(p => p.PackageHash).Distinct().ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);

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
        if (plan.Action == PackageAction.Refused) return new(false, plan.Reason, $"بسته اجرا نمی‌شود: {plan.Reason}");

        string? backup = null;
        try
        {
            string en, fa;
            switch (plan.Action)
            {
                case PackageAction.Import:   // SCRUM-1272: a definitions package has no other step
                    en = fa = "";
                    break;
                case PackageAction.Feed:
                case PackageAction.Refeed:
                {
                    var fed = await feeds.ApplyAsync(manifest, files, hash, ["SystemAdmin"], actor);
                    if (!fed.Ok) return await RecordAsync(hash, manifest, actor, null, false, fed.Error ?? fed.Summary);
                    en = fa = (plan.Action == PackageAction.Refeed ? "Refeed: " : "") + fed.Summary;
                    break;
                }
                default:    // install and update: the schema first (the update service takes the backup and stops when it fails)
                {
                    var applied = await updates.ApplyAsync("Admin", actor);
                    backup = applied.BackupFile;
                    if (!applied.Succeeded) return await RecordAsync(hash, manifest, actor, backup, false, applied.Message);
                    en = fa = applied.Message;
                    break;
                }
            }
            if (read.Definitions.Count > 0)
            {
                // SCRUM-1272: the definitions of any package become drafts in the runner's open change set (before, they were shipped and published at once); the check and the admin publish follow
                var imported = await packages.ImportAsync(read.Definitions, actor);
                if (!imported.Ok) return await RecordAsync(hash, manifest, actor, backup, false, Join(en, imported.Message.En), Join(fa, imported.Message.Fa));
                en = Join(en, imported.Message.En);
                fa = Join(fa, imported.Message.Fa);
            }
            var converted = await shipper.UpgradeStoredAsync();   // SCRUM-1217: customer definitions get settings and inputs
            if (converted > 0)
            {
                en = Join(en, $"{converted} definition versions converted to settings and inputs.");
                fa = Join(fa, $"{converted} نسخهٔ تعریف به تنظیمات و ورودی‌ها تبدیل شد.");
            }
            return await RecordAsync(hash, manifest, actor, backup, true, en, fa);
        }
        catch (Exception e)
        {
            log.LogError(e, "Migrator run by {Actor} of package {Hash} failed", actor, hash[..12]);
            return await RecordAsync(hash, manifest, actor, backup, false, "The run failed and was stopped: " + e.Message, "اجرا شکست خورد و متوقف شد: " + e.Message);
        }
    }

    private static string Join(string first, string next) => string.IsNullOrEmpty(first) ? next : $"{first} {next}";

    private async Task<MigratorResult> RecordAsync(string hash, PackageManifest manifest, string actor, string? backup, bool succeeded, string summary, string? summaryFa = null)
    {
        db.AppliedPackages.Add(new AppliedPackage
        {
            PackageHash = hash, Kind = manifest.Kind.ToString().ToLowerInvariant(), Version = manifest.ToVersion, Succeeded = succeeded,
            Summary = summary.Length > 1000 ? summary[..1000] : summary, BackupPoint = backup, AppliedBy = actor, AppliedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        log.LogInformation("Migrator run by {Actor}: package {Hash} {Result}", actor, hash[..12], succeeded ? "applied" : "failed");
        return new(succeeded, summary, summaryFa);
    }
}
