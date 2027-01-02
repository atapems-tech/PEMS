using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Checks;
using PEMS.Licensing;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Context;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Services;

namespace PEMS.Web.Updates;

/// <summary>The one file for the supplier (<see cref="VersionReport"/>): the versions, the definitions changed here, the state of the licence, what came of each
/// update and package, and of the last one every check, fault and conflict. It names no person and holds no record (<see cref="ReportText"/>).</summary>
public sealed class VersionReports(ProgramUpdates updates, LicenseManager licence, IInstallKeyStore keys, IServiceScopeFactory scopes)
{
    public async Task<(string Name, string Text)> CreateAsync(CancellationToken ct, TrialResult? trial = null)
    {
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var installed = await InstalledVersions.ReadAsync(db, ct);
        var packages = await db.AppliedPackages.AsNoTracking().Where(p => p.Kind == "definitions" || p.Kind == "feed").ToListAsync(ct);
        var status = await licence.InspectAsync(ct);
        using var signer = keys.Load() ?? keys.Create();   // an installation that never asked for a licence has none
        var report = new VersionReport
        {
            CreatedUtc = DateTimeOffset.UtcNow, Product = DefinitionPackages.ProductVersion, InstallPub = signer.PublicKey, InstallId = status.InstallId, LicenceId = status.LicenceId,
            LicenceState = status.State.ToString(), Changed = installed.Changed,
            Modules = [.. installed.Modules.Where(m => m.Release is not null).Select(m => new ListPart(m.Key, ListPart.Module, m.Release!.Version, m.Release.Fits))],
            Updates = [.. updates.Ended.Select(u => new ReportedUpdate(u.Sha256, u.From, u.To, u.Word, u.Fault,
                AtUtc(u.AtUtc))).Concat(packages.Select(p => new ReportedUpdate(p.PackageHash, null, p.Version, p.Succeeded ? "Done" : "Failed", null,
                AtUtc(p.AppliedAtUtc)))).OrderByDescending(u => u.AtUtc)],
            Attempt = trial is null ? Last() : Of(trial),
        };
        return (NameOf(report), VersionReportFile.Create(report, signer));
    }

    /// <summary>The report of an installation that stopped: nothing is installed, so it is signed with a key for this one file.</summary>
    public static (string Name, string Text) OfInstall(string version, IReadOnlyList<ServerCheck> checks, string? step, string why, Func<string, string> clean)
    {
        using var signer = InstallKeyVerifier.ForOneFile();
        var now = DateTimeOffset.UtcNow;
        var lines = checks.Select(c => Line(c)).Append(new("install.step", nameof(CheckState.Stop), $"{step}: {why}", null))
            .Select(l => l with { Found = ReportText.Clean(clean(l.Found)), ToDo = l.ToDo is null ? null : clean(l.ToDo) }).ToList();
        var report = new VersionReport
        {
            CreatedUtc = now, Product = version, Modules = [], InstallPub = signer.PublicKey, Attempt = new(null, version, ReportedAttempt.NotInstalled, null, now, lines, [], []),
        };
        return (NameOf(report), VersionReportFile.Create(report, signer));
    }

    /// <summary>The last update as it stands or ended; null when nothing was looked at.</summary>
    private ReportedAttempt? Last()
    {
        var checks = updates.Checks.Select(Line).ToList();
        if (checks.Count == 0) return null;
        var trial = updates.Trial;
        if (updates.Now is { Back: null } state && (!state.IsOver || updates.Ended.Count == 0)) return Made(state.From, state.To, state.Stage.ToString(), state.Fault, state.Detail, state.SinceUtc);
        return updates.Ended.FirstOrDefault(u => u.Back is null) is { } ended ? Made(ended.From, ended.To, ended.Word, ended.Fault, ended.Detail, ended.AtUtc) : null;

        ReportedAttempt Made(string? from, string? to, string result, string? fault, string? detail, DateTime at)
        {
            // what stopped the start itself stands in no check
            if (fault is not (null or "Checks")) checks.Add(new("update." + fault, nameof(CheckState.Stop), ReportText.Clean(detail ?? fault), null));
            return new(from, to, result, fault, AtUtc(at), checks, trial?.Conflicts ?? [], trial?.Applied ?? []);
        }
    }

    private static ReportedAttempt Of(TrialResult trial)
        => new(null, DefinitionPackages.ProductVersion, trial.State.ToString(), null, DateTimeOffset.UtcNow, trial.Checks.Select(Line).ToList(), trial.Conflicts ?? [], trial.Applied ?? []);

    private static ReportedCheck Line(ServerCheck check)
        => new(check.Key, check.State.ToString(), ReportText.Clean(DefaultTexts.In(check.Found, "en")), check.ToDo is null ? null : DefaultTexts.In(check.ToDo, "en"));

    private static string NameOf(VersionReport report)
        => $"pems-{report.Product}-{report.CreatedUtc.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}{VersionReportFile.Extension}";

    private static DateTimeOffset AtUtc(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
