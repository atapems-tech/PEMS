namespace PEMS.Persistence.Recovery;

/// <summary>Which backups may go.</summary>
public static class BackupRetention
{
    /// <summary>Those beyond the newest <paramref name="count"/> and those older than <paramref name="days"/>. Never the newest good one, and never one made
    /// before an update until the next update is done; a broken one only goes by its age, so it takes the place of none.</summary>
    /// <param name="wayBack">how long after an update the version before is offered: what was made for it stays at least so long.</param>
    /// <param name="updateBeforeLast">when the update before the last one ended; null when there was none, so no update is followed by another.</param>
    public static IReadOnlyList<BackupInfo> TooMany(IReadOnlyList<BackupInfo> all, int count, int days, DateTime utcNow, DateTime? updateBeforeLast,
        TimeSpan wayBack = default)
    {
        bool IsWayBack(BackupInfo b) => b is { Kind: BackupKind.BeforeUpdate or BackupKind.BeforeWayBack, State: not BackupState.Broken }
            && (updateBeforeLast is null || b.CreatedAtUtc > updateBeforeLast || b.CreatedAtUtc > utcNow - wayBack);
        var usable = all.Where(b => b.State != BackupState.Broken).OrderByDescending(b => b.CreatedAtUtc).ToList();
        var newest = usable.FirstOrDefault(b => b.State == BackupState.Good) ?? usable.FirstOrDefault();
        var beyond = usable.Where(b => !IsWayBack(b)).Skip(count).ToHashSet();
        return all.Where(b => b != newest && !IsWayBack(b) && (beyond.Contains(b) || b.CreatedAtUtc < utcNow.AddDays(-days))).ToList();
    }
}
