using PEMS.Domain.Entities;

namespace PEMS.Application.DTOs;

/// <summary>Where the database stands relative to the migrations shipped with this application build.</summary>
public enum DatabaseSetupState
{
    /// <summary>The server or database cannot be reached.</summary>
    Unreachable = 0,

    /// <summary>Empty database: the next run is an install (creates the whole schema).</summary>
    FirstRun = 1,

    /// <summary>Schema exists but has no migration history (not created by this migrator): never touched automatically.</summary>
    UnmanagedSchema = 2,

    /// <summary>An existing database with migrations still to apply: the next run is an update.</summary>
    UpdateAvailable = 3,

    /// <summary>Every shipped migration is applied.</summary>
    UpToDate = 4,

    /// <summary>The database has migrations this build does not know: the application is older than the database.</summary>
    DatabaseNewerThanApplication = 5
}

/// <summary>Pure rule that tells an install from an update.</summary>
public static class DatabaseSetupClassifier
{
    public static DatabaseSetupState Classify(
        bool hasUserTables,
        IReadOnlyCollection<string> appliedMigrations,
        IReadOnlyCollection<string> knownMigrations)
    {
        if (appliedMigrations.Count == 0)
            return hasUserTables ? DatabaseSetupState.UnmanagedSchema : DatabaseSetupState.FirstRun;

        var known = new HashSet<string>(knownMigrations, StringComparer.Ordinal);
        if (appliedMigrations.Any(a => !known.Contains(a)))
            return DatabaseSetupState.DatabaseNewerThanApplication;

        var applied = new HashSet<string>(appliedMigrations, StringComparer.Ordinal);
        return knownMigrations.Any(k => !applied.Contains(k))
            ? DatabaseSetupState.UpdateAvailable
            : DatabaseSetupState.UpToDate;
    }
}

public class DatabaseUpdateStatusDto
{
    public DatabaseSetupState State { get; set; }
    public string Summary { get; set; } = string.Empty;

    /// <summary>The version of this program, and the date of its source.</summary>
    public string? ProductVersion { get; set; }
    public DateOnly? BuildDate { get; set; }
    public int KnownMigrationCount { get; set; }
    public int AppliedMigrationCount { get; set; }
    public string? LastAppliedMigration { get; set; }
    public string? LatestKnownMigration { get; set; }
    public List<string> PendingMigrations { get; set; } = new();

    /// <summary>Migrations in the database that this application does not contain (a feature branch, or a newer version).</summary>
    public List<string> UnknownMigrations { get; set; } = new();

    /// <summary>The database came from another branch: it has migrations this version does not know, and this version has some it never got.</summary>
    public bool IsMixed => UnknownMigrations.Count > 0 && PendingMigrations.Count > 0;
    public List<DatabaseUpdateRun> RecentRuns { get; set; } = new();

    /// <summary>Setting Database:BackupBeforeUpdate - an update first takes a COPY_ONLY backup and stops if it fails.</summary>
    public bool BackupBeforeUpdate { get; set; }

    /// <summary>The newest install of the definitions: its time, whether it ended well, and what it did. Null while the schema is not up to date or nothing was
    /// installed.</summary>
    public DateTime? InstalledAtUtc { get; set; }
    public bool? InstallSucceeded { get; set; }
    public string? InstallSummary { get; set; }
}

/// <summary>A definition of the product this installation changed: <paramref name="Parts"/> are the parts that differ from the product's.
/// <paramref name="Module"/> and <paramref name="Model"/> are its address in the editor; the second is empty for a module.</summary>
public sealed record KeptDefinition(string Title, string Module, string Model, string Parts);

public class DatabaseUpdateResultDto
{
    public bool Succeeded { get; set; }
    public bool NothingToDo { get; set; }
    public string Message { get; set; } = string.Empty;
    public int MigrationsApplied { get; set; }

    /// <summary>The server or the login of the database cannot take this version; nothing was changed.</summary>
    public bool Refused { get; set; }
    public DatabaseSetupState StateBefore { get; set; }
    public DatabaseSetupState StateAfter { get; set; }

    /// <summary>The pre-update backup file (path on the SQL Server machine), when one was taken.</summary>
    public string? BackupFile { get; set; }
}
