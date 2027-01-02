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
    /// <summary>After the name of an encrypted file.</summary>
    public const string Closed = ".enc";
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

    /// <summary>The bytes of one backup of today, without compression.</summary>
    public async Task<long> NeededAsync(CancellationToken ct) => await database.SizeAsync(ct) + _files.Size();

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
        DeleteLeftOpen();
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
                Refuse(SpaceRefusal(places.Folder, await NeededAsync(ct)));
                Directory.CreateDirectory(FolderOf(made.Id));
                Describe(made);   // without a fault: it is being made, or was cut
            }
            // the database first: every file it names is then still there when the folders are read
            made = await WithDatabaseAsync(made, facts, ct);
            Describe(made);
            var read = await database.ReadBackAsync(DatabaseFileOf(made), ct) || await RestoresAsync(DatabaseFileOf(made), ct);
            if (places.Folder is not null) made = await WithFilesAsync(made, ct);
            if (places.Folder is not null && places.Password?.Invoke() is { } password) made = await CloseAsync(made, password, ct);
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

    /// <summary>A login without the right to ask SQL Server to read a backup restores it into its trial database instead.</summary>
    private async Task<bool> RestoresAsync(string file, CancellationToken ct)
    {
        try { return await database.OnTrialAsync(file, _ => Task.FromResult(true), ct); }
        catch (SqlException ex) when (DatabaseBackup.IsNoTrial(ex))
        {
            log.LogWarning(ex, "The login of the database may neither read a backup back nor restore it into {Trial}; {File} counts as not read.", database.Trial, file);
            return false;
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
    /// <param name="wayBack">how long the version before is offered after an update.</param>
    public async Task CleanUpAsync(int count, int days, TimeSpan wayBack, CancellationToken ct)
    {
        if (places.Folder is null) return;
        await One.WaitAsync(ct);
        try
        {
            foreach (var backup in BackupRetention.TooMany(List(), count, days, Clock.UtcNow, await database.UpdateBeforeLastAsync(ct), wayBack))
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
            foreach (var file in new[] { FilesFile, DatabaseFile })
            {
                File.Delete(Path.Combine(FolderOf(backup.Id), file));
                File.Delete(Path.Combine(FolderOf(backup.Id), file + Closed));
            }
            if (backup.DatabaseFile is not { } elsewhere) return true;
            if (!File.Exists(elsewhere) && !File.Exists(elsewhere + Closed))
                throw new FileNotFoundException("The file is not on this machine, or its folder is closed to the program.", elsewhere);
            File.Delete(elsewhere);
            File.Delete(elsewhere + Closed);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The files of backup {Id} could not be deleted; delete {File} by hand.", backup.Id, DatabaseFileOf(backup));
            return false;
        }
    }

    // ---- with a password

    /// <summary>Encrypts both files, reads what was written and deletes the open ones.</summary>
    private async Task<BackupInfo> CloseAsync(BackupInfo backup, BackupPassword password, CancellationToken ct)
    {
        var (key, kept) = password.NewKey(backup.Kind is BackupKind.BeforeUpdate or BackupKind.BeforeRestore or BackupKind.BeforeWayBack ? places.Here : null);
        foreach (var (purpose, file) in FilesOf(backup))
            try
            {
                Refuse(SpaceRefusal(Path.GetDirectoryName(file)!, new FileInfo(file).Length));
                await BackupCipher.EncryptAsync(file, file + Closed, key, purpose, ct);
                if (!await BackupCipher.IsWholeAsync(file + Closed, key, purpose, ct)) throw new InvalidDataException(Say("backup.filesDamaged"));
                File.Delete(file);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or FileNotFoundException or DirectoryNotFoundException)
            {
                throw new IOException(Say("backup.password.closedFile", file), ex);   // only SQL Server reaches it, so it would stay open
            }
        return backup with { Lock = kept };
    }

    /// <summary>The key of a backup, by the password or because it is one this server brings back by itself; null when neither opens it.</summary>
    public byte[]? KeyOf(BackupInfo backup, string? password)
        => backup.Lock?.KeyHere(places.Here) ?? (string.IsNullOrEmpty(password) ? null : backup.Lock?.KeyBy(password));

    /// <summary>Does <paramref name="work"/> while the files of the backup lie there open; an encrypted one is closed again afterwards.</summary>
    private async Task<T> OpenedAsync<T>(BackupInfo backup, byte[]? key, Func<Task<T>> work, bool databaseOnly = false)
    {
        if (backup.Lock is null) return await work();
        key ??= KeyOf(backup, null) ?? throw new InvalidOperationException(Say("backup.password.needed"));
        var files = FilesOf(backup).Where(f => !databaseOnly || f.Purpose == DatabaseFile).ToList();
        try
        {
            foreach (var (purpose, file) in files)
            {
                File.Delete(file);   // what a cut left
                // SQL Server reads the database with its own account, so that file has the rights of its folder
                await BackupCipher.DecryptAsync(file + Closed, () => purpose == FilesFile ? places.PrivateFile(file) : File.Create(file), key, purpose, CancellationToken.None);
            }
            return await work();
        }
        finally
        {
            foreach (var (_, file) in files) DeleteOpen(file);
        }
    }

    private void DeleteOpen(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogError(ex, "{File} is not encrypted and could not be deleted; delete it by hand.", file); }
    }

    /// <summary>A cut may leave open files of an encrypted backup, or those of a backup that never ended. A day later nobody works with them.</summary>
    private void DeleteLeftOpen()
    {
        bool IsOld(string file) => File.Exists(file) && File.GetLastWriteTimeUtc(file) < Clock.UtcNow.AddDays(-1);
        foreach (var (_, file) in List().Where(b => b.Lock is not null || b.State == BackupState.Broken).SelectMany(FilesOf).Where(f => IsOld(f.File))) DeleteOpen(file);
    }

    private static string NowOf(BackupInfo backup, string file) => backup.Lock is null ? file : file + Closed;

    private (string Purpose, string File)[] FilesOf(BackupInfo backup) => [(DatabaseFile, DatabaseFileOf(backup)), (FilesFile, Path.Combine(FolderOf(backup.Id), FilesFile))];

    // ---- restoring

    /// <summary>Why this backup cannot be restored now; null when it can.</summary>
    /// <param name="known">the migrations of this program: a backup of a newer one holds more than it understands.</param>
    public async Task<TranslatableText?> RefusalAsync(BackupInfo backup, IReadOnlyCollection<string> known, CancellationToken ct)
    {
        if (backup.State == BackupState.Broken) return DefaultTexts.Text("backup.refused.broken");
        if (backup.Migration is { } last && !known.Contains(last)) return DefaultTexts.Format("backup.refused.newer", backup.Version ?? last);
        // an open database elsewhere may lie where only SQL Server sees it
        if (FilesOf(backup).Any(f => (backup.Lock is not null || f.File != backup.DatabaseFile) && !File.Exists(NowOf(backup, f.File))))
            return DefaultTexts.Text("backup.refused.files");
        var facts = await database.FactsAsync(ct);
        if (!facts.MayRestore) return DefaultTexts.Format("backup.refused.right", facts.Login);
        var (files, rows) = (_files.Size(), await database.SizeAsync(ct));
        return SpaceRefusal(places.Folder!, rows + files + Math.Max(0, backup.FilesUnpacked - files)
                + (backup.Lock is null ? 0 : (backup.DatabaseBytes ?? 0) + backup.FilesBytes))
            ?? (facts.DataPath is { } data && IsHere(facts) ? SpaceRefusal(data, Math.Max(0, (backup.DatabaseBytes ?? 0) - rows)) : null);
    }

    /// <summary>Makes a fresh backup, then puts back the database and the folders of <paramref name="id"/>; when that fails, those of the fresh one. Nobody may
    /// work in the program meanwhile. It is not cancelled: half a restore is the worst of all.</summary>
    /// <param name="key">of an encrypted backup that does not open by itself (<see cref="KeyOf"/>).</param>
    public async Task<RestoreRecord> RestoreAsync(string id, string? by, byte[]? key = null)
    {
        var record = Keep(new RestoreRecord(id, null, Clock.UtcNow, by, RestoreState.Running));
        try
        {
            await CheckAsync(id, key);
            record = Keep(record with { Fresh = (await MakeAsync(BackupKind.BeforeRestore, by, CancellationToken.None)).Id });
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Backup {Id} is damaged, or no fresh one could be made: nothing was restored.", id);
            return Keep(record with { State = RestoreState.NotStarted, Reason = ex.GetBaseException().Message });
        }
        try
        {
            await BringBackAsync(id, key);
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
            await BringBackAsync(record.Fresh!, null);
            return Keep(record with { State = RestoreState.WentBack });
        }
        catch (Exception ex)
        {
            log.LogCritical(ex, "The backup {Id} made before the restore could not be put back either. docs/deployment/BACKUP_AND_RESTORE.md says what to do.", record.Fresh);
            return Keep(record with { State = RestoreState.NeedsHelp, Reason = $"{record.Reason} {ex.GetBaseException().Message}" });
        }
    }

    /// <summary>Reads the whole backup once more: a disk or a copy may have damaged it since.</summary>
    private async Task CheckAsync(string id, byte[]? key)
    {
        var backup = Needed(id);
        if (backup.Lock is not null)
        {
            key ??= KeyOf(backup, null) ?? throw new InvalidOperationException(Say("backup.password.needed"));
            foreach (var (purpose, file) in FilesOf(backup))
                if (!await BackupCipher.IsWholeAsync(file + Closed, key, purpose, CancellationToken.None)) throw new InvalidDataException(Say("backup.filesDamaged"));
            return;
        }
        if (await DataArchive.HashAsync(Path.Combine(FolderOf(id), FilesFile), CancellationToken.None) != backup.FilesHash)
            throw new InvalidDataException(Say("backup.filesDamaged"));
        await database.ReadBackAsync(DatabaseFileOf(backup), CancellationToken.None);
    }

    private BackupInfo Needed(string id) => Find(id) ?? throw new FileNotFoundException(Say("backup.refused.files"));

    private async Task BringBackAsync(string id, byte[]? key)
    {
        await One.WaitAsync();
        try
        {
            var backup = Needed(id);
            await OpenedAsync(backup, key, async () =>
            {
                await database.RestoreAsync(DatabaseFileOf(backup), CancellationToken.None);
                await _files.ReadAsync(Path.Combine(FolderOf(id), FilesFile), CancellationToken.None);
                return true;
            });
        }
        finally { One.Release(); }
    }

    // ---- the trial database, to try something on real rows

    public string Trial => database.Trial;

    /// <summary>Does <paramref name="work"/> with the connection string of the trial database while it holds the rows of a backup that was just made.</summary>
    public Task<T> OnTrialAsync<T>(BackupInfo backup, Func<string, Task<T>> work, CancellationToken ct)
        => OpenedAsync(backup, null, () => database.OnTrialAsync(DatabaseFileOf(backup), work, ct), databaseOnly: true);

    /// <summary>What an update needs of the database server to be safe; null when it is there.</summary>
    public async Task<TranslatableText?> NoTrialAsync(CancellationToken ct)
        => await database.FactsAsync(ct) is { MayRestore: true } and ({ OwnsTrial: true } or { MayCreateDatabase: true }) ? null : DefaultTexts.Format("update.trial.none", Trial);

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
