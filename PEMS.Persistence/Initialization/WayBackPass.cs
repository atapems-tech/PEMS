using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Initialization;

/// <summary>An older program does not open a database a newer one has changed, but for the way back to the version before (plan/adr/0018): the newer program
/// wrote a row of <see cref="AppliedPackage"/> of kind <see cref="Kind"/>, for this one version and for the migrations of that moment. It counts until another
/// version is installed.</summary>
public static class WayBackPass
{
    public const string Kind = "way-back";

    /// <summary>The newer program lets <paramref name="version"/> in.</summary>
    public static async Task WriteAsync(PEMSDbContext db, string version, string? by, CancellationToken ct = default)
    {
        db.AppliedPackages.Add(new AppliedPackage { Kind = Kind, Version = version, PackageHash = await SealAsync(db, ct), Succeeded = true, AppliedBy = by });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>True when <paramref name="version"/> may open this database as it is.</summary>
    public static async Task<bool> OpensAsync(PEMSDbContext db, string version, CancellationToken ct = default)
    {
        var pass = await db.AppliedPackages.AsNoTracking().Where(p => p.Kind == Kind).OrderByDescending(p => p.AppliedPackageId).FirstOrDefaultAsync(ct);
        return pass is { Succeeded: true } && pass.Version == version && pass.PackageHash == await SealAsync(db, ct)
            && !await InstallRecord.Rows(db).AnyAsync(p => p.AppliedPackageId > pass.AppliedPackageId && p.Version != version, ct);
    }

    /// <summary>Everything that ever changed this database, the files of the definitions too.</summary>
    private static async Task<string> SealAsync(PEMSDbContext db, CancellationToken ct)
    {
        var ran = (await db.Database.GetAppliedMigrationsAsync(ct)).Concat((await Definitions.DefinitionMigrations.RanAsync(db, ct)).Keys).Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', ran))));
    }
}
