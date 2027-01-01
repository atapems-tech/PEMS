using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Checks;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Services;

public class DatabaseUpdateService : IDatabaseUpdateService
{
    // One run per process at a time; the start lock covers other instances (and EF Core's own lock the migrations).
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly PEMSDbContext _db;
    private readonly ILogger<DatabaseUpdateService> _logger;
    private readonly int _migrationCommandTimeoutMinutes;
    private readonly bool _backupBeforeUpdate;
    private readonly string? _backupDirectory;
    private readonly DefinitionInstall? _install;

    /// <param name="migrationCommandTimeoutMinutes">Setting Database:MigrationCommandTimeoutMinutes; the host always passes it. The default exists only so
    /// tests can build the service without the settings.</param>
    /// <param name="backupBeforeUpdate">setting Database:BackupBeforeUpdate: an update first takes a COPY_ONLY backup and is not started when
    /// the backup fails.</param>
    /// <param name="backupDirectory">Setting Database:BackupDirectory: a folder on the SQL Server machine; empty = the instance's default backup
    /// folder.</param>
    /// <param name="install">what follows the schema, the definitions of this version; null in a test of the schema alone.</param>
    public DatabaseUpdateService(PEMSDbContext db, ILogger<DatabaseUpdateService> logger, int migrationCommandTimeoutMinutes = 10,
        bool backupBeforeUpdate = false, string? backupDirectory = null, DefinitionInstall? install = null)
    {
        _db = db;
        _logger = logger;
        _migrationCommandTimeoutMinutes = migrationCommandTimeoutMinutes;
        _backupBeforeUpdate = backupBeforeUpdate;
        _backupDirectory = string.IsNullOrWhiteSpace(backupDirectory) ? null : backupDirectory.Trim();
        _install = install;
    }

    public async Task<DatabaseUpdateStatusDto> GetStatusAsync(CancellationToken ct = default)
    {
        var known = _db.Database.GetMigrations().Concat(_install?.Migrations ?? []).Order(StringComparer.Ordinal).ToList();
        var dto = new DatabaseUpdateStatusDto
        {
            KnownMigrationCount = known.Count,
            LatestKnownMigration = known.LastOrDefault(),
            BackupBeforeUpdate = _backupBeforeUpdate,
            ProductVersion = _install?.Build?.Version.ToString(),
            BuildDate = _install?.Build?.BuildDate
        };

        bool canConnect;
        try { canConnect = await _db.Database.CanConnectAsync(ct); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The database does not answer");
            canConnect = false;
        }

        if (!canConnect)
        {
            dto.State = DatabaseSetupState.Unreachable;
            dto.Summary =
                Say("database.notReached");
            return dto;
        }

        var applied = (await _db.Database.GetAppliedMigrationsAsync(ct)).Concat(await RanFilesAsync(ct)).Order(StringComparer.Ordinal).ToList();
        var hasUserTables = await HasUserTablesAsync(ct);

        dto.AppliedMigrationCount = applied.Count;
        dto.LastAppliedMigration = applied.LastOrDefault();
        dto.State = DatabaseSetupClassifier.Classify(hasUserTables, applied, known);

        var appliedSet = new HashSet<string>(applied, StringComparer.Ordinal);
        dto.PendingMigrations = known.Where(k => !appliedSet.Contains(k)).ToList();
        dto.UnknownMigrations = applied.Except(known, StringComparer.Ordinal).ToList();
        dto.Summary = DatabaseUpdateTexts.Describe(dto);

        if (applied.Count > 0)
            dto.RecentRuns = await LoadRecentRunsAsync(ct);
        if (dto.State == DatabaseSetupState.UpToDate && await InstallRecord.Rows(_db).AsNoTracking().FirstOrDefaultAsync(ct) is { } install)
            (dto.InstalledAtUtc, dto.InstallSucceeded, dto.InstallSummary) = (install.AppliedAtUtc, install.Succeeded, install.Summary);

        return dto;
    }

    public async Task<DatabaseUpdateResultDto> ApplyAsync(string trigger, string? performedBy, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var result = await MigrateAsync(trigger, performedBy, ct);
            if (result.Succeeded && _install is not null) await InstallAsync(_install, result, performedBy, ct);
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<OperationAnswer> ReinstallAsync(string? performedBy, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var status = await GetStatusAsync(ct);
            if (status.State != DatabaseSetupState.UpToDate || _install is null) return Told(false, "database.reinstall.notNow", status.State);
            // the record is opened first: a run that stops half-way is taken up by the next start
            await InstallRecord.ReopenAsync(_db, "an administrator asked for it on the database update page.", ct);
            var result = new DatabaseUpdateResultDto { Succeeded = true };
            await InstallAsync(_install, result, performedBy, ct);
            var ended = result.Succeeded && await InstallRecord.Rows(_db).AsNoTracking().Select(r => r.Succeeded).FirstOrDefaultAsync(ct);
            return Told(result.Succeeded, ended ? "database.reinstall.done" : result.Succeeded ? "database.reinstall.problems" : "database.reinstall.failed");
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<OperationAnswer> AdoptAsync(string? performedBy, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await using var one = await StartLock.AcquireAsync(_db, new StartLockOptions(TimeSpan.FromMinutes(_migrationCommandTimeoutMinutes)), _logger, ct);
            var state = (await GetStatusAsync(ct)).State;
            if (state != DatabaseSetupState.UnmanagedSchema) return Told(false, "database.adopt.notNow", state);
            if (await DatabaseAdoption.RefusalAsync(_db, ct) is { } refusal) return Told(false, refusal.Text, refusal.Values);
            var run = new DatabaseUpdateRun { StartedAtUtc = Clock.UtcNow, Trigger = "Admin", Mode = "Adopted", PerformedBy = performedBy, Succeeded = true };
            run.MigrationsApplied = await DatabaseAdoption.WriteAsync(_db, ct);
            run.ToMigration = _db.Database.GetMigrations().Last();
            await RecordRunAsync(run, ct);
            _logger.LogWarning("The database was taken up as it is at {Migration}, by {Actor}.", run.ToMigration, performedBy);
            return Told(true, "database.adopt.done", run.MigrationsApplied);
        }
        finally
        {
            Gate.Release();
        }
    }

    public Task<List<KeptDefinition>> KeptAsync(string? culture = null, CancellationToken ct = default) => KeptDefinitions.ReadAsync(_db, culture, ct);

    private static OperationAnswer Told(bool success, string text, params object[] values)
    {
        var told = DefaultTexts.Format(text, values);
        return new OperationAnswer(success, DefaultTexts.In(told, "en"), DefaultTexts.In(told, "fa"));
    }

    /// <summary>What this version ships follows the schema, in the same call for the start, the update page and a package. A failure makes the result a
    /// failure; the next run takes it up.</summary>
    private async Task InstallAsync(DefinitionInstall install, DatabaseUpdateResultDto result, string? performedBy, CancellationToken ct)
    {
        try
        {
            var done = await install.RunAsync(performedBy, ct);
            if (done == DefinitionInstall.Unchanged) return;
            result.NothingToDo = false;
            result.Message += " " + done;
            result.StateAfter = (await GetStatusAsync(ct)).State;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "The definitions of this version could not be installed.");
            result.Succeeded = false;
            result.Message += " " + Say("database.definitionsNotInstalled", ex.GetBaseException().Message);
        }
    }

    private async Task<DatabaseUpdateResultDto> MigrateAsync(string trigger, string? performedBy, CancellationToken ct)
    {
        await using var one = await StartLock.AcquireAsync(_db, new StartLockOptions(TimeSpan.FromMinutes(_migrationCommandTimeoutMinutes)), _logger, ct);
        var status = await GetStatusAsync(ct);
        var result = new DatabaseUpdateResultDto { StateBefore = status.State, StateAfter = status.State };
        if (status.State == DatabaseSetupState.UpToDate)
        {
            result.Succeeded = true;
            result.NothingToDo = true;
            result.Message = Say("database.alreadyUpToDate");
            return result;
        }
        if (status.State is DatabaseSetupState.Unreachable or DatabaseSetupState.UnmanagedSchema or DatabaseSetupState.DatabaseNewerThanApplication)
        {
            result.Message = status.Summary;
            return result;
        }

        var install = status.State == DatabaseSetupState.FirstRun;
        if (await RefusalAsync(install, ct) is { } refusal)   // before the first table and before the backup: nothing was changed
        {
            (result.Refused, result.Message) = (true, refusal);
            return result;
        }
        var run = new DatabaseUpdateRun
        {
            StartedAtUtc = Clock.UtcNow, Trigger = trigger, Mode = install ? "FirstRun" : "Update", PerformedBy = performedBy,
            FromMigration = status.LastAppliedMigration, ToMigration = status.LastAppliedMigration
        };
        // The rollback point of an update is a backup taken right before it. An install has nothing to lose.
        if (_backupBeforeUpdate && !install && await BackupFailureAsync(run, ct) is { } reason)
        {
            result.Message = DatabaseUpdateTexts.NotStarted(reason);
            await RecordRunAsync(run, ct);
            return result;
        }

        try
        {
            _logger.LogInformation("Database {Mode}: applying {Count} migration(s), latest {Latest}.", run.Mode, status.PendingMigrations.Count,
                status.LatestKnownMigration);
            _db.Database.SetCommandTimeout(TimeSpan.FromMinutes(_migrationCommandTimeoutMinutes));
            await _db.Database.MigrateAsync(ct);
            var tables = _db.Database.GetMigrations().ToList();   // the files of the definitions follow with the install
            run.Succeeded = true;
            run.ToMigration = tables[^1];
            run.MigrationsApplied = status.PendingMigrations.Intersect(tables).Count();
        }
        catch (Exception ex)
        {
            run.Error = Truncate(ex.GetBaseException().Message, 2000);
            _logger.LogError(ex, "Database {Mode} failed.", run.Mode);
        }

        result.Succeeded = run.Succeeded;
        result.BackupFile = run.BackupFile;
        result.MigrationsApplied = run.MigrationsApplied;
        result.Message = DatabaseUpdateTexts.OutcomeOf(run, install);
        await RecordRunAsync(run, ct);
        result.StateAfter = (await GetStatusAsync(ct)).State;
        return result;
    }

    /// <summary>Why this database server or login cannot take the install or the update; null when it can. What only should be known goes to the log.</summary>
    private async Task<string?> RefusalAsync(bool install, CancellationToken ct)
    {
        var checks = DatabaseChecks.Of(await DatabaseFacts.ReadAsync(_db.Database.GetConnectionString()!, ct), _backupBeforeUpdate && !install);
        foreach (var check in checks.Where(c => c.State != CheckState.Good)) _logger.LogWarning("Database check: {Found} {ToDo}", check.Found, check.ToDo);
        return ServerCheck.Refusal(checks);
    }

    /// <summary>Takes the backup of an update and notes its file in <paramref name="run"/>; returns why it failed, null when it is there.</summary>
    private async Task<string?> BackupFailureAsync(DatabaseUpdateRun run, CancellationToken ct)
    {
        try
        {
            run.BackupFile = await BackupAsync(ct);
            _logger.LogInformation("Database pre-update backup written to {BackupFile}.", run.BackupFile);
            return null;
        }
        catch (Exception ex)
        {
            var reason = ex.GetBaseException().Message;
            _logger.LogError(ex, "Database pre-update backup failed; the update was not started.");
            run.Error = Truncate("Pre-update backup failed: " + reason, 2000);
            return reason;
        }
    }

    /// <summary>Full COPY_ONLY backup of the current database (does not break the customer's own backup chain), with CHECKSUM. The folder is on the SQL
    /// Server machine: Database:BackupDirectory, or the instance default backup folder. Restore: docs/deployment/CODE_FIRST_DATABASE.md "Rollback".</summary>
    private async Task<string> BackupAsync(CancellationToken ct)
    {
        var connection = _db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed) await connection.OpenAsync(ct);
        try
        {
            var directory = _backupDirectory;
            if (directory is null)
            {
                await using var folder = connection.CreateCommand();
                // InstanceDefaultBackupPath exists from SQL Server 2019; older instances fall back to the data folder.
                folder.CommandText =
                    "SELECT CAST(COALESCE(SERVERPROPERTY('InstanceDefaultBackupPath'), SERVERPROPERTY('InstanceDefaultDataPath')) AS nvarchar(4000))";
                directory = await folder.ExecuteScalarAsync(ct) as string;
                if (string.IsNullOrWhiteSpace(directory))
                    throw new InvalidOperationException(
                        Say("database.backupFolderUnknown"));
            }

            var file = BackupFilePath(directory, connection.Database, Clock.UtcNow);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = _migrationCommandTimeoutMinutes * 60;
            command.CommandText = "BACKUP DATABASE @database TO DISK = @file WITH COPY_ONLY, INIT, CHECKSUM";
            command.Parameters.Add(new SqlParameter("@database", SqlDbType.NVarChar, 128) { Value = connection.Database });
            command.Parameters.Add(new SqlParameter("@file", SqlDbType.NVarChar, 4000) { Value = file });
            await command.ExecuteNonQueryAsync(ct);
            return file;
        }
        finally
        {
            if (wasClosed) await connection.CloseAsync();
        }
    }

    /// <summary>"&lt;folder&gt;&lt;sep&gt;&lt;database&gt;_preupdate_yyyyMMdd_HHmmss.bak"; the separator follows the folder (a Linux SQL Server in a
    /// container uses '/'). Characters other than letters, digits, '-' and '_' in the database name become '_'.</summary>
    public static string BackupFilePath(string directory, string database, DateTime utcNow)
    {
        var separator = directory.Contains('/') && !directory.Contains('\\') ? '/' : '\\';
        var safeName = new string(database.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return directory.TrimEnd('/', '\\') + separator + $"{safeName}_preupdate_{utcNow:yyyyMMdd_HHmmss}.bak";
    }

    private async Task<bool> HasUserTablesAsync(CancellationToken ct)
    {
        var connection = _db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed) await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            // dbo only: Hangfire installs its own [HangFire] schema before the migrator runs.
            command.CommandText =
                "SELECT COUNT(*) FROM sys.tables WHERE SCHEMA_NAME(schema_id) = N'dbo' AND name NOT LIKE N'[_][_]EF%'";
            return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) > 0;
        }
        finally
        {
            if (wasClosed) await connection.CloseAsync();
        }
    }

    /// <summary>The migration files of the definitions this database had; none while it is older than their record.</summary>
    private async Task<IEnumerable<string>> RanFilesAsync(CancellationToken ct)
    {
        if (_install is null) return [];
        try { return (await DefinitionMigrations.RanAsync(_db, ct)).Keys; }
        catch (SqlException ex)
        {
            _logger.LogDebug(ex, "The record of the migration files is not available yet.");
            return [];
        }
    }

    private async Task<List<DatabaseUpdateRun>> LoadRecentRunsAsync(CancellationToken ct)
    {
        try
        {
            return await _db.DatabaseUpdateRuns.AsNoTracking().OrderByDescending(r => r.StartedAtUtc).Take(20).ToListAsync(ct);
        }
        catch (Exception ex)
        {
            // The history table arrives with a migration; before that there is nothing to show.
            _logger.LogDebug(ex, "Database update history is not available yet.");
            return [];
        }
    }

    private async Task RecordRunAsync(DatabaseUpdateRun run, CancellationToken ct)
    {
        try
        {
            run.CompletedAtUtc = Clock.UtcNow;
            _db.DatabaseUpdateRuns.Add(run);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            // A failed run can leave the history table missing; the log above already holds the outcome.
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex, "Could not record the database update run.");
        }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];
}
