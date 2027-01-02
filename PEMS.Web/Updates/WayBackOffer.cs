using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;

namespace PEMS.Web.Updates;

/// <summary>The version before the one that runs, kept beside the state of the updates until another update is done.</summary>
/// <param name="Backup">The backup from right before the update.</param>
/// <param name="IsLossless">The trial showed that the version before opens the database as the update left it.</param>
public sealed record VersionBefore(string Version, string Since, DateTime AtUtc, string? Backup, bool IsLossless);

/// <summary>Records of one kind that were added and changed since an update.</summary>
public sealed record ChangedSince(string Entity, int Added, int Changed);

/// <summary>The way back to the version before, for some days after an update: whether there is one, and what it would cost.</summary>
public sealed class WayBackOffer(ProgramUpdates updates, BackupStore backups, IConfiguration settings, IServiceScopeFactory scopes)
{
    public const string Hours = "Updates:WayBackHours";
    private const int UsualHours = 72;

    public static TimeSpan Lasts(IConfiguration settings) => TimeSpan.FromHours(settings.GetValue(Hours, UsualHours));

    /// <summary>The version to go back to and until when; null when there is none, or something else is going on.</summary>
    public (VersionBefore Before, DateTime UntilUtc)? Now()
    {
        if (!updates.IsPossible || updates.Now is { IsOver: false } || updates.Before is not { } before || before.Since != updates.Version) return null;
        var until = before.AtUtc + Lasts(settings);
        return until > DateTime.UtcNow && Directory.Exists(updates.FolderOf(before.Version))
            && (before.IsLossless || backups.Find(before.Backup) is { State: not BackupState.Broken }) ? (before, until) : null;
    }

    /// <summary>What was entered since the update, by kind, as the audit log has it: what a way back with the old backup leaves out.</summary>
    public async Task<IReadOnlyList<ChangedSince>> SinceAsync(VersionBefore before, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var from = Clock.Local(DateTime.SpecifyKind(before.AtUtc, DateTimeKind.Utc));
        var found = await scope.ServiceProvider.GetRequiredService<PEMSDbContext>().AuditLogs.AsNoTracking().Where(a => a.Timestamp > from && a.UserId != null)
            .GroupBy(a => new { a.EntityName, IsNew = a.Action == "Insert" })
            .Select(g => new { g.Key.EntityName, g.Key.IsNew, Count = g.Select(a => a.EntityKeyValue).Distinct().Count() }).ToListAsync(ct);
        return found.GroupBy(f => f.EntityName).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ChangedSince(g.Key, g.Where(f => f.IsNew).Sum(f => f.Count), g.Where(f => !f.IsNew).Sum(f => f.Count))).ToList();
    }
}
