using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PEMS.Licensing;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Web.Services;
using PEMS.Web.Updates;

namespace PEMS.Web.Definitions;

/// <summary><c>version.report</c>: the signed file for the supplier to download: the versions, the definitions changed here, the state of the licence and what
/// came of each update and package. It is the receipt of an update too.</summary>
public sealed class VersionReportAction(ProgramUpdates updates, LicenseManager licence, IInstallKeyStore keys, IServiceScopeFactory scopes)
    : DefinitionHandler("version.report"), IActionHandler
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var installed = await InstalledVersions.ReadAsync(db, ct);
        var packages = await db.AppliedPackages.AsNoTracking().Where(p => p.Kind == "definitions" || p.Kind == "feed").ToListAsync(ct);
        var status = await licence.InspectAsync(ct);
        using var signer = keys.Load() ?? keys.Create();   // an installation that never asked for a licence has none
        var now = DateTimeOffset.UtcNow;
        var report = new VersionReport
        {
            CreatedUtc = now, Product = DefinitionPackages.ProductVersion, InstallPub = signer.PublicKey, InstallId = status.InstallId, LicenceId = status.LicenceId,
            LicenceState = status.State.ToString(), Changed = installed.Changed,
            Modules = [.. installed.Modules.Where(m => m.Release is not null).Select(m => new ListPart(m.Key, ListPart.Module, m.Release!.Version, m.Release.Fits))],
            Updates = [.. updates.Ended.Select(u => new ReportedUpdate(u.Sha256, u.From, u.To, u.Result.ToString(), u.Fault,
                AtUtc(u.AtUtc))).Concat(packages.Select(p => new ReportedUpdate(p.PackageHash, null, p.Version, p.Succeeded ? "Done" : "Failed", null,
                AtUtc(p.AppliedAtUtc)))).OrderByDescending(u => u.AtUtc)],
        };
        var name = $"pems-{report.Product}-{now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}{VersionReportFile.Extension}";
        return ActionOutcome.Download(new FileResult(Encoding.UTF8.GetBytes(VersionReportFile.Create(report, signer)), name, "application/octet-stream"));
    }

    private static DateTimeOffset AtUtc(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
