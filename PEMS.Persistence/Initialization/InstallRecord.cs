using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Initialization;

/// <summary>
/// SCRUM-1397: what is written of an install: a row of <see cref="AppliedPackage"/> of kind <see cref="Kind"/> with the hash of the content, whether it
/// ended well, its time and what it did. Only the newest row counts, so an application that goes back to an older version installs that one again.
/// </summary>
public static class InstallRecord
{
    /// <summary>The kind of the record: the content of the product itself, beside the packages run by an administrator.</summary>
    public const string Kind = "product";

    public const string Running = "Not finished: the install was started and did not end. The next start takes it up.";

    /// <summary>The records, the newest first.</summary>
    public static IQueryable<AppliedPackage> Rows(PEMSDbContext db) => db.AppliedPackages.Where(p => p.Kind == Kind).OrderByDescending(p => p.AppliedPackageId);

    public static Task<AppliedPackage?> NewestAsync(PEMSDbContext db, CancellationToken ct = default) => Rows(db).FirstOrDefaultAsync(ct);

    public static async Task<bool> IsInstalledAsync(PEMSDbContext db, string hash, CancellationToken ct = default)
        => await NewestAsync(db, ct) is { Succeeded: true } newest && newest.PackageHash == hash;

    /// <summary>The open record of a run that begins: the open one of the same content is taken up, else a new row.</summary>
    public static async Task<AppliedPackage> OpenAsync(PEMSDbContext db, string hash, string? version, string actor, CancellationToken ct = default)
    {
        var record = await NewestAsync(db, ct);
        if (record is not { Succeeded: false } || record.PackageHash != hash)
            record = db.AppliedPackages.Add(new AppliedPackage { Kind = Kind, PackageHash = hash }).Entity;
        record.Version = version;
        record.AppliedBy = actor;
        await CloseAsync(db, record, false, Running, ct);
        return record;
    }

    public static Task CloseAsync(PEMSDbContext db, AppliedPackage record, bool succeeded, string summary, CancellationToken ct = default)
    {
        record.Succeeded = succeeded;
        record.Summary = summary.Length > 1000 ? summary[..1000] : summary;
        record.AppliedAtUtc = DateTime.UtcNow;
        return db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The installed content does not hold any more (<paramref name="reason"/>: what follows a publish did not take effect, or an administrator asks for
    /// it): the next run installs again. Nothing to do when the record is open already, or there is none.
    /// </summary>
    public static async Task ReopenAsync(PEMSDbContext db, string reason, CancellationToken ct = default)
    {
        if (await NewestAsync(db, ct) is { Succeeded: true } record) await CloseAsync(db, record, false, "The next start repeats it: " + reason, ct);
    }
}
