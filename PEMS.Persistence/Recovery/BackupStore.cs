using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Recovery;

/// <summary>Backup and restore of this installation, for the update, the page, the daily job and the trial of an update. One backup is a folder: the database,
/// the data folder and a description, all of one moment. Without a data folder it is the database alone, as the update takes it, and nothing is
/// listed.</summary>
public sealed class BackupStore(BackupPlaces places, DatabaseBackup database, ILogger<BackupStore> log)
{
    private const string DatabaseFile = "database.bak", FilesFile = "data.zip", Description = "backup.json", LastRestoreFile = "restore.json";
    private const long Mb = 1 << 20;

    // one at a time: two backups at once only slow each other down, and none is made while one is put back
    private static readonly SemaphoreSlim One = new(1, 1);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly DataArchive _files = new(places.Data, places.PrivateFile);

    /// <summary>Only the database, for an installation without a data folder.</summary>
    public static BackupStore DatabaseOnly(string connectionString, int timeoutMinutes, string? databaseFolder, ILogger<BackupStore> log)
        => new(BackupPlaces.DatabaseOnly(databaseFolder), new DatabaseBackup(connectionString, timeoutMinutes), log);

    /// <summary>Whole backups are made, listed and restored.</summary>
    public bool IsWhole => places.Folder is not null;
    public string? Folder => places.Folder;
    public bool IsBusy => One.CurrentCount == 0;

    /// <summary>The last restore; null when there was none.</summary>
    public RestoreRecord? LastRestore => places.Folder is { } folder ? Read<RestoreRecord>(Path.Combine(folder, LastRestoreFile)) : null;

    /// <summary>The newest first.</summary>
    public IReadOnlyList<BackupInfo> List() => !Directory.Exists(places.Folder) ? []
        : Directory.EnumerateDirectories(places.Folder)
            .Select(d => Read<BackupInfo>(Path.Combine(d, Description)) is { } b ? b with { Id = Path.GetFileName(d) } : null).OfType<BackupInfo>()
            .OrderByDescending(b => b.CreatedAtUtc).ToList();

    public BackupInfo? Find(string? id) => List().FirstOrDefault(b => b.Id == id);

    /// <summary>Where SQL Server wrote the database of a backup.</summary>
    public string DatabaseFileOf(BackupInfo backup) => backup.DatabaseFile ?? Path.Combine(FolderOf(backup.Id), DatabaseFile);

    /// <summary>Writes a backup and reads it back. Throws when it is not good; one in the data folder stays in the list as broken, with the reason.</summary>
    public async Task<BackupInfo> MakeAsync(BackupKind kind, string? by, CancellationToken ct)
    {
        await One.WaitAsync(ct);
        try { return await MakeNowAsync(kind, by, ct); }
        finally { One.Release(); }
    }

    private async Task<BackupInfo> MakeNowAsync(BackupKind kind, string? by, CancellationToken ct)
    {
        var now = Clock.UtcNow;
        var (version, migration) = await database.ContentAsync(ct);
        var facts = await database.FactsAsync(ct);
        var made = new BackupInfo
        {
            Id = now.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture), CreatedAtUtc = now, Kind = kind, By = by, Version = version,
            Migration = migration, Database = facts.Database, State = BackupState.Broken,
        };
        try
        {
            if (places.Folder is not null)
            {
                Refuse(SpaceRefusal(places.Folder, await database.SizeAsync(ct) + _files.Size()));
                Directory.CreateDirectory(FolderOf(made.Id));
                Describe(made);   // without a fault: it is being made, or was cut
            }
            // the database first: every file it names is then still there when the folders are read
            made = await WithDatabaseAsync(made, facts, ct);
            Describe(made);
            var read = await database.ReadBackAsync(DatabaseFileOf(made), ct);
            if (!read) log.LogWarning("The login of the database may not ask SQL Server to read a backup back; {File} counts as not read.", DatabaseFileOf(made));
            if (places.Folder is not null) made = await WithFilesAsync(made, ct);
            made = made with { State = read ? BackupState.Good : BackupState.Unread };
            Describe(made);
            log.LogInformation("Backup {Id} ({Kind}) is written; its database lies in {File}.", made.Id, kind, DatabaseFileOf(made));
            return made;
        }
        catch (Exception ex)
        {
            if (places.Folder is not null && Directory.Exists(FolderOf(made.Id)))
            {
                Describe(made with { Fault = ex.GetBaseException().Message });
                DeleteFiles(made);
            }
            throw;
        }
    }

    private async Task<BackupInfo> WithDatabaseAsync(BackupInfo backup, DatabaseFacts facts, CancellationToken ct)
    {
        if (places.Folder is not null && places.DatabaseFolder is null && IsHere(facts))
            try
            {
                var beside = DatabaseFileOf(backup);
                await database.WriteAsync(beside, ct);
                return backup with { DatabaseBytes = new FileInfo(beside).Length, DatabaseHash = await HashAsync(beside, ct) };
            }
            catch (SqlException ex) when (DatabaseBackup.IsNoPlace(ex))
            {
                log.LogInformation("SQL Server may not write in {Folder}, so the database goes to its own backup folder.", places.Folder);
            }
        var file = DatabaseBackup.FilePath(places.DatabaseFolder ?? await database.OwnFolderAsync(ct), backup.Database,
            backup.Kind == BackupKind.BeforeUpdate ? "preupdate" : "backup", backup.CreatedAtUtc);
        await database.WriteAsync(file, ct);
        return backup with { DatabaseFile = file };
    }

    private async Task<BackupInfo> WithFilesAsync(BackupInfo backup, CancellationToken ct)
    {
        var zip = Path.Combine(FolderOf(backup.Id), FilesFile);
        var (hash, unpacked) = await _files.WriteAsync(zip, ct);
        if (await DataArchive.HashAsync(zip, ct) != hash) throw new InvalidDataException(Say("backup.filesDamaged"));
        return backup with { FilesHash = hash, FilesUnpacked = unpacked, FilesBytes = new FileInfo(zip).Length };
    }

    /// <summary>Null when the account of the program may not read what SQL Server wrote; SQL Server itself reads it back.</summary>
    private async Task<string?> HashAsync(string file, CancellationToken ct)
    {
        try { return await DataArchive.HashAsync(file, ct); }
        catch (UnauthorizedAccessException ex)
        {
            log.LogInformation(ex, "{File} can be read by SQL Server only, so it has no checksum of its own.", file);
            return null;
        }
    }

    // ---- keeping

    /// <summary>Deletes what is too much or too old. A backup whose files this program may not delete stays in the list.</summary>
    public async Task CleanUpAsync(int count, int days, CancellationToken ct)
    {
        if (places.Folder is null) return;
        await One.WaitAsync(ct);
        try
        {
            foreach (var backup in BackupRetention.TooMany(List(), count, days, Clock.UtcNow, await database.UpdateBeforeLastAsync(ct)))
                if (DeleteFiles(backup))
                {
                    Directory.Delete(FolderOf(backup.Id), recursive: true);
                    log.LogInformation("Backup {Id} was deleted: more than {Count} newer ones, or older than {Days} days.", backup.Id, count, days);
                }
        }
        finally { One.Release(); }
    }

    /// <summary>The database and the folders of a backup; its description stays. False when a file could not be deleted: it lies on another machine, or its
    /// folder is closed to the program.</summary>
    private bool DeleteFiles(BackupInfo backup)
    {
        try
        {
            File.Delete(Path.Combine(FolderOf(backup.Id), FilesFile));
            File.Delete(Path.Combine(FolderOf(backup.Id), DatabaseFile));
            if (backup.DatabaseFile is not { } elsewhere) return true;
            if (!File.Exists(elsewhere)) throw new FileNotFoundException("The file is not on this machine, or its folder is closed to the program.", elsewhere);
            File.Delete(elsewhere);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The files of backup {Id} could not be deleted; delete {File} by hand.", backup.Id, DatabaseFileOf(backup));
            return false;
        }
    }

    // ---- restoring

    /// <summary>Why this backup cannot be restored now; null when it can.</summary>
    /// <param name="known">the migrations of this program: a backup of a newer one holds more than it understands.</param>
    public async Task<TranslatableText?> RefusalAsync(BackupInfo backup, IReadOnlyCollection<string> known, CancellationToken ct)
    {
        if (backup.State == BackupState.Broken) return DefaultTexts.Text("backup.refused.broken");
        if (backup.Migration is { } last && !known.Contains(last)) return DefaultTexts.Format("backup.refused.newer", backup.Version ?? last);
        if (!File.Exists(Path.Combine(FolderOf(backup.Id), FilesFile)) || (backup.DatabaseFile is null && !File.Exists(DatabaseFileOf(backup))))
            return DefaultTexts.Text("backup.refused.files");
        var facts = await database.FactsAsync(ct);
        if (!await database.MayRestoreAsync(ct)) return DefaultTexts.Format("backup.refused.right", facts.Login);
        var (files, rows) = (_files.Size(), await database.SizeAsync(ct));
        return SpaceRefusal(places.Folder!, rows + files + Math.Max(0, backup.FilesUnpacked - files))
            ?? (facts.DataPath is { } data && IsHere(facts) ? SpaceRefusal(data, Math.Max(0, (backup.DatabaseBytes ?? 0) - rows)) : null);
    }

    /// <summary>Makes a fresh backup, then puts back the database and the folders of <paramref name="id"/>; when that fails, those of the fresh one. Nobody may
    /// work in the program meanwhile. It is not cancelled: half a restore is the worst of all.</summary>
    public async Task<RestoreRecord> RestoreAsync(string id, string? by)
    {
        var record = Keep(new RestoreRecord(id, null, Clock.UtcNow, by, RestoreState.Running));
        try
        {
            await CheckAsync(id);
            record = Keep(record with { Fresh = (await MakeAsync(BackupKind.BeforeRestore, by, CancellationToken.None)).Id });
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Backup {Id} is damaged, or no fresh one could be made: nothing was restored.", id);
            return Keep(record with { State = RestoreState.NotStarted, Reason = ex.GetBaseException().Message });
        }
        try
        {
            await BringBackAsync(id);
            log.LogInformation("Backup {Id} is restored.", id);
            return Keep(record with { State = RestoreState.Done });
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Backup {Id} could not be restored; the state before it comes back.", id);
            return await GoBackAsync(record with { Reason = ex.GetBaseException().Message });
        }
    }

    /// <summary>A start after a restore that was cut, or whose way back failed: the state before it comes back. Null when there is nothing to do.</summary>
    public async Task<RestoreRecord?> TakeUpAsync(CancellationToken ct)
    {
        if (LastRestore is not { State: RestoreState.Running or RestoreState.NeedsHelp } record) return null;
        if (record.Fresh is null) return Keep(record with { State = RestoreState.NotStarted, Reason = Say("backup.cut") });
        await database.WaitAsync(log, ct);
        return await GoBackAsync(record with { Reason = record.Reason ?? Say("backup.cut") });
    }

    private async Task<RestoreRecord> GoBackAsync(RestoreRecord record)
    {
        try
        {
            await BringBackAsync(record.Fresh!);
            return Keep(record with { State = RestoreState.WentBack });
        }
        catch (Exception ex)
        {
            log.LogCritical(ex, "The backup {Id} made before the restore could not be put back either. docs/deployment/BACKUP_AND_RESTORE.md says what to do.", record.Fresh);
            return Keep(record with { State = RestoreState.NeedsHelp, Reason = $"{record.Reason} {ex.GetBaseException().Message}" });
        }
    }

    /// <summary>Reads the whole backup once more: a disk or a copy may have damaged it since.</summary>
    private async Task CheckAsync(string id)
    {
        var backup = Needed(id);
        if (await DataArchive.HashAsync(Path.Combine(FolderOf(id), FilesFile), CancellationToken.None) != backup.FilesHash)
            throw new InvalidDataException(Say("backup.filesDamaged"));
        await database.ReadBackAsync(DatabaseFileOf(backup), CancellationToken.None);
    }

    private BackupInfo Needed(string id) => Find(id) ?? throw new FileNotFoundException(Say("backup.refused.files"));

    private async Task BringBackAsync(string id)
    {
        await One.WaitAsync();
        try
        {
            await database.RestoreAsync(DatabaseFileOf(Needed(id)), CancellationToken.None);
            await _files.ReadAsync(Path.Combine(FolderOf(id), FilesFile), CancellationToken.None);
        }
        finally { One.Release(); }
    }

    // ---- a second database, to try something on real rows

    /// <summary>Restores the database of a backup into a new database beside the own one and returns its name; the files stay untouched. The login needs the
    /// right to make a database.</summary>
    public Task<string> RestoreCopyAsync(BackupInfo backup, CancellationToken ct) => database.RestoreCopyAsync(DatabaseFileOf(backup), ct);

    /// <summary>Drops a database <see cref="RestoreCopyAsync"/> made; any other name is refused.</summary>
    public Task DropCopyAsync(string name, CancellationToken ct) => database.DropCopyAsync(name, ct);

    // ---- the files of the folder

    private static bool IsHere(DatabaseFacts facts) => facts.Machine.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    private string FolderOf(string id) => Path.Combine(places.Folder ?? "", id);

    private TranslatableText? SpaceRefusal(string folder, long bytes)
        => places.FreeMb(folder) is { } free && free < bytes / Mb + 1 ? DefaultTexts.Format("backup.refused.space", folder, free, bytes / Mb + 1) : null;

    private static void Refuse(TranslatableText? reason)
    {
        if (reason is not null) throw new IOException(reason.Resolve(CultureInfo.CurrentUICulture, "en"));
    }

    private void Describe(BackupInfo backup)
    {
        if (places.Folder is not null) Write(Path.Combine(FolderOf(backup.Id), Description), backup);
    }

    private RestoreRecord Keep(RestoreRecord record)
    {
        Write(Path.Combine(places.Folder!, LastRestoreFile), record);
        return record;
    }

    /// <summary>Written beside its place and then moved there, so a cut never leaves half a description.</summary>
    private static void Write<T>(string path, T content)
    {
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(content, Json));
        File.Move(path + ".new", path, overwrite: true);
    }

    private T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "{File} cannot be read, so it is left out.", path);
            return null;
        }
    }
}
