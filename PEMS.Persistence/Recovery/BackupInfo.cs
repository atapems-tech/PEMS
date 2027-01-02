using Microsoft.AspNetCore.DataProtection;

namespace PEMS.Persistence.Recovery;

/// <summary>Why a backup was made.</summary>
public enum BackupKind { Asked, Planned, BeforeUpdate, BeforeRestore, BeforeWayBack }

/// <summary>Good: written and read back. Unread: written, but the login may not ask SQL Server to read it back. Broken: it does not count.</summary>
public enum BackupState { Good, Unread, Broken }

/// <summary>The description of one backup, the file <c>backup.json</c> in its folder: the database and the data folder of one moment.</summary>
public sealed record BackupInfo
{
    /// <summary>The name of its folder: the moment it was begun, UTC.</summary>
    public required string Id { get; init; }
    public required DateTime CreatedAtUtc { get; init; }
    public BackupKind Kind { get; init; }
    public string? By { get; init; }
    public BackupState State { get; init; }
    /// <summary>Why it is broken.</summary>
    public string? Fault { get; init; }
    /// <summary>The program that installed this database last, and the last migration in it.</summary>
    public string? Version { get; init; }
    public string? Migration { get; init; }
    public required string Database { get; init; }
    /// <summary>The path on the machine of the database server; null when the file lies beside this description.</summary>
    public string? DatabaseFile { get; init; }
    /// <summary>Null when this machine cannot read the file.</summary>
    public long? DatabaseBytes { get; init; }
    public string? DatabaseHash { get; init; }
    public long FilesBytes { get; init; }
    /// <summary>The space the files take when they are back.</summary>
    public long FilesUnpacked { get; init; }
    public string? FilesHash { get; init; }
    /// <summary>Set when both files are encrypted: each then has <see cref="BackupStore.Closed"/> after its name; sizes and checksums are those of the content.</summary>
    public BackupLock? Lock { get; init; }
}

/// <summary>NotStarted: nothing was changed. WentBack: the state before the restore is back. NeedsHelp: that failed too.</summary>
public enum RestoreState { Running, Done, NotStarted, WentBack, NeedsHelp }

/// <summary>The last restore, the file <c>restore.json</c>: one that is still running at a start was cut and is taken back.</summary>
public sealed record RestoreRecord(string Backup, string? Fresh, DateTime AtUtc, string? By, RestoreState State, string? Reason = null);

/// <summary>Where backups go and what goes along with the database.</summary>
/// <param name="Folder">The folder of the backups; null: only the database is backed up, and there is no list.</param>
/// <param name="Data">The folders of the data, each under the name it has in a backup.</param>
/// <param name="DatabaseFolder">A folder of the database server that a setting names; null: beside the description when the server can write there, else its
/// own backup folder.</param>
/// <param name="FreeMb">The free space of the drive of a folder; null when it is not known.</param>
/// <param name="PrivateFile">A new file that only the administrators and the account of the program may read.</param>
/// <param name="Password">What is kept of the password of the backups now; null: they are not encrypted.</param>
/// <param name="Here">What only this server opens.</param>
public sealed record BackupPlaces(string? Folder, IReadOnlyDictionary<string, string> Data, string? DatabaseFolder, Func<string, long?> FreeMb,
    Func<string, Stream> PrivateFile, Func<BackupPassword?>? Password = null, IDataProtector? Here = null)
{
    /// <summary>Only a database, in the folder a setting names or the one of the server.</summary>
    public static BackupPlaces DatabaseOnly(string? databaseFolder = null)
        => new(null, new Dictionary<string, string>(), string.IsNullOrWhiteSpace(databaseFolder) ? null : databaseFolder.Trim(), _ => null, File.Create);
}
