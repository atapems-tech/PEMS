using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;
using static PEMS.Shared.Localization.CurrentText;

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
    private readonly TimeProvider _clock;

    /// <param name="migrationCommandTimeoutMinutes">Setting Database:MigrationCommandTimeoutMinutes; the host always passes it. The default exists only so
    /// tests can build the service without the settings.</param>
    /// <param name="backupBeforeUpdate">SCRUM-280, setting Database:BackupBeforeUpdate: an update first takes a COPY_ONLY backup and is not started when
    /// the backup fails.</param>
    /// <param name="backupDirectory">Setting Database:BackupDirectory: a folder on the SQL Server machine; empty = the instance's default backup
    /// folder.</param>
    /// <param name="install">SCRUM-1397: what follows the schema, the definitions of this version; null in a test of the schema alone.</param>
    public DatabaseUpdateService(PEMSDbContext db, ILogger<DatabaseUpdateService> logger, int migrationCommandTimeoutMinutes = 10,
        bool backupBeforeUpdate = false, string? backupDirectory = null, DefinitionInstall? install = null, TimeProvider? clock = null)
    {
        _db = db;
        _logger = logger;
        _migrationCommandTimeoutMinutes = migrationCommandTimeoutMinutes;
        _backupBeforeUpdate = backupBeforeUpdate;
        _backupDirectory = string.IsNullOrWhiteSpace(backupDirectory) ? null : backupDirectory.Trim();
        _install = install;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<DatabaseUpdateStatusDto> GetStatusAsync(CancellationToken ct = default)
    {
        var known = _db.Database.GetMigrations().ToList();
        var dto = new DatabaseUpdateStatusDto
        {
            KnownMigrationCount = known.Count,
            LatestKnownMigration = known.LastOrDefault(),
            BackupBeforeUpdate = _backupBeforeUpdate
        };

        bool canConnect;
        try { canConnect = await _db.Database.CanConnectAsync(ct); }
        catch { canConnect = false; }

        if (!canConnect)
        {
            dto.State = DatabaseSetupState.Unreachable;
            dto.Summary =
                T("سرور پایگاه داده یا خود پایگاه داده در دسترس نیست. ", "The database server or database cannot be reached. ")
                    + T("رشته‌ی اتصال و وجود پایگاه داده را بررسی کنید.", "Check the connection string and that the database exists.");
            return dto;
        }

        var applied = (await _db.Database.GetAppliedMigrationsAsync(ct)).ToList();
        var hasUserTables = await HasUserTablesAsync(ct);

        dto.AppliedMigrationCount = applied.Count;
        dto.LastAppliedMigration = applied.LastOrDefault();
        dto.State = DatabaseSetupClassifier.Classify(hasUserTables, applied, known);

        var appliedSet = new HashSet<string>(applied, StringComparer.Ordinal);
        dto.PendingMigrations = known.Where(k => !appliedSet.Contains(k)).ToList();
        dto.UnknownMigrations = applied.Except(known, StringComparer.Ordinal).ToList();
        dto.Summary = Describe(dto);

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

    private static OperationAnswer Told(bool success, string text, params object[] values)
    {
        var told = DefaultTexts.Format(text, values);
        return new OperationAnswer(success, DefaultTexts.In(told, "en"), DefaultTexts.In(told, "fa"));
    }

    /// <summary>SCRUM-1397: what this version ships follows the schema, in the same call for the start, the update page and a package. A failure makes the
    /// result a failure; the next run takes it up.</summary>
    private async Task InstallAsync(DefinitionInstall install, DatabaseUpdateResultDto result, string? performedBy, CancellationToken ct)
    {
        try
        {
            var done = await install.RunAsync(performedBy, ct);
            if (done == DefinitionInstall.Unchanged) return;
            result.NothingToDo = false;
            result.Message += " " + done;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "The definitions of this version could not be installed.");
            result.Succeeded = false;
            result.Message +=
                T(" تعریف‌های این نسخه ", " The definitions of this version ")
                    + T($"نصب نشد: {ex.GetBaseException().Message} ", $"could not be installed: {ex.GetBaseException().Message} ")
                + T("علت را برطرف کنید و به‌روزرسانی یا برنامه را دوباره اجرا کنید؛ ", "Fix the cause and run the update or start again; ")
                + T("کار از همین‌جا ادامه می‌یابد.", "it goes on from here.");
        }
    }

    private async Task<DatabaseUpdateResultDto> MigrateAsync(string trigger, string? performedBy, CancellationToken ct)
    {
        // one instance at a time takes the backup and migrates
        await using var one = await StartLock.AcquireAsync(_db, new StartLockOptions(TimeSpan.FromMinutes(_migrationCommandTimeoutMinutes)), _logger, ct);
        var status = await GetStatusAsync(ct);
        var result = new DatabaseUpdateResultDto { StateBefore = status.State, StateAfter = status.State };
        if (status.State == DatabaseSetupState.UpToDate)
        {
            result.Succeeded = true;
            result.NothingToDo = true;
            result.Message = T("پایگاه داده از پیش به‌روز است.", "The database is already up to date.");
            return result;
        }
        if (status.State is DatabaseSetupState.Unreachable or DatabaseSetupState.UnmanagedSchema or DatabaseSetupState.DatabaseNewerThanApplication)
        {
            result.Message = status.Summary;
            return result;
        }

        var install = status.State == DatabaseSetupState.FirstRun;
        var run = new DatabaseUpdateRun
        {
            StartedAtUtc = _clock.GetUtcNow().UtcDateTime, Trigger = trigger, Mode = install ? "FirstRun" : "Update", PerformedBy = performedBy,
            FromMigration = status.LastAppliedMigration, ToMigration = status.LastAppliedMigration
        };
        // SCRUM-280: the rollback point of an update is a backup taken right before it. An install has nothing to lose.
        if (_backupBeforeUpdate && !install && await BackupFailureAsync(run, ct) is { } reason)
        {
            result.Message = NotStarted(reason);
            await RecordRunAsync(run, ct);
            return result;
        }

        try
        {
            _logger.LogInformation("Database {Mode}: applying {Count} migration(s), latest {Latest}.", run.Mode, status.PendingMigrations.Count,
                status.LatestKnownMigration);
            _db.Database.SetCommandTimeout(TimeSpan.FromMinutes(_migrationCommandTimeoutMinutes));
            await _db.Database.MigrateAsync(ct);
            run.Succeeded = true;
            run.ToMigration = status.LatestKnownMigration;
            run.MigrationsApplied = status.PendingMigrations.Count;
        }
        catch (Exception ex)
        {
            run.Error = Truncate(ex.GetBaseException().Message, 2000);
            _logger.LogError(ex, "Database {Mode} failed.", run.Mode);
        }

        result.Succeeded = run.Succeeded;
        result.BackupFile = run.BackupFile;
        result.MigrationsApplied = run.MigrationsApplied;
        result.Message = OutcomeOf(run, install);
        await RecordRunAsync(run, ct);
        result.StateAfter = (await GetStatusAsync(ct)).State;
        return result;
    }

    private static string NotStarted(string reason) =>
        T("به‌روزرسانی پایگاه داده آغاز نشد، ", "Database update was not started ")
            + T($"چون گرفتن نسخه‌ی پشتیبان ناموفق بود: {reason} ", $"because the pre-update backup failed: {reason} ")
        + T("مشکل پشتیبان‌گیری را برطرف کنید ", "Fix the backup ")
        + T("(دسترسی، Database:BackupDirectory، فضای دیسک)، ", "(permissions, Database:BackupDirectory, disk space) ")
        + T("یا خودتان نسخه‌ی پشتیبان بگیرید ", "or take a backup by hand ")
        + T("و Database:BackupBeforeUpdate=false بگذارید.", "and set Database:BackupBeforeUpdate=false.");

    private static string OutcomeOf(DatabaseUpdateRun run, bool install) => (run.Succeeded, install) switch
    {
        (true, true) => T($"پایگاه داده نصب شد ({run.MigrationsApplied} مهاجرت اجرا شد).", $"Database installed ({run.MigrationsApplied} migrations applied)."),
        (true, false) =>
            T($"پایگاه داده به‌روز شد ({run.MigrationsApplied} مهاجرت اجرا شد).", $"Database updated ({run.MigrationsApplied} migration(s) applied)."),
        (_, true) => T($"نصب پایگاه داده ناموفق بود: {run.Error}", $"Database install failed: {run.Error}"),
        _ => T($"به‌روزرسانی پایگاه داده ناموفق بود: {run.Error}", $"Database update failed: {run.Error}")
    } + (run.BackupFile is null ? "" : T(" نسخه‌ی پشتیبان پیش از به‌روزرسانی: ", " Pre-update backup: ") + run.BackupFile);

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

    private static string First(IEnumerable<string> migrations) => string.Join(", ", migrations.Take(3));

    private static string Describe(DatabaseUpdateStatusDto s) => s.State switch
    {
        DatabaseSetupState.FirstRun =>
            T("پایگاه داده خالی است. ", "The database is empty. ")
                + T("با اجرا، ساختار آن نصب می‌شود ", "Applying will install the schema ")
                + T($"({s.PendingMigrations.Count} مهاجرت).", $"({s.PendingMigrations.Count} migrations)."),
        DatabaseSetupState.UpdateAvailable =>
            T($"{s.PendingMigrations.Count} به‌روزرسانی در انتظار است. ", $"{s.PendingMigrations.Count} update(s) are pending. ")
                + T("نسخه‌ی پشتیبان بگیرید و سپس اجرا کنید.", "Take a backup, then apply."),
        DatabaseSetupState.UpToDate =>
            T("پایگاه داده با این نسخه‌ی برنامه به‌روز است.", "The database is up to date with this application version."),
        DatabaseSetupState.UnmanagedSchema =>
            T("پایگاه داده جدول دارد ولی تاریخچه‌ی مهاجرت ندارد ", "The database has tables but no migration history ")
                + T("(این برنامه آن را نساخته است). ", "(it was not created by this migrator). ")
            + T("چنین پایگاهی خودکار تغییر نمی‌کند؛ ", "It is never changed automatically; ")
            + T("آن را در یک پایگاه خالی بازیابی کنید یا خط پایه‌ی آن را دستی ثبت کنید.", "restore it into an empty database or baseline it manually."),
        DatabaseSetupState.DatabaseNewerThanApplication when s.IsMixed =>
            T($"پایگاه داده آمیخته است: {s.UnknownMigrations.Count} ", $"The database is mixed: it has {s.UnknownMigrations.Count} ")
                + T("مهاجرت دارد که در این نسخه نیست ", "migration(s) this version does not contain ")
                + T($"({First(s.UnknownMigrations)}) ", $"({First(s.UnknownMigrations)}) ")
            + T($"و {s.PendingMigrations.Count} مهاجرت این نسخه را ندارد ", $"and misses {s.PendingMigrations.Count} of this version ")
            + T($"({First(s.PendingMigrations)}). ", $"({First(s.PendingMigrations)}). ")
            + T("احتمالاً شاخه‌ی دیگری از آن استفاده کرده است. ", "It was probably used by another branch. ")
            + T("برای هر شاخه یک پایگاه جدا به کار ببرید: ", "Use one database per branch: ")
            + T("در env/local.secrets.env نام تازه‌ای برای Database= بگذارید، ", "give this one a new Database= name in env/local.secrets.env, ")
            + T("یا نسخه‌ی پشتیبان پیش از اجرای شاخه‌ی دیگر را بازیابی کنید.", "or restore a backup taken before the other branch ran."),
        DatabaseSetupState.DatabaseNewerThanApplication =>
            T("پایگاه داده مهاجرت‌هایی دارد که در این نسخه‌ی برنامه نیست. ", "The database has migrations this application version does not contain. ")
                + T("نسخه‌ی هماهنگ یا جدیدتر برنامه را نصب کنید.", "Deploy the matching or newer application version."),
        _ => T("وضعیت نامشخص است.", "The state is unknown.")
    };

    /// <summary>
    /// Full COPY_ONLY backup of the current database (does not break the customer's own backup chain), with CHECKSUM.
    /// The folder is on the SQL Server machine: Database:BackupDirectory, or the instance default backup folder.
    /// Restore: docs/deployment/CODE_FIRST_DATABASE.md "Rollback".
    /// </summary>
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
                        T("پوشه‌ی پیش‌فرض پشتیبان SQL Server مشخص نیست؛ ", "The SQL Server default backup folder is unknown; ")
                            + T("تنظیم Database:BackupDirectory را پر کنید.", "set Database:BackupDirectory."));
            }

            var file = BackupFilePath(directory, connection.Database, _clock.GetUtcNow().UtcDateTime);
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

    /// <summary>
    /// "&lt;folder&gt;&lt;sep&gt;&lt;database&gt;_preupdate_yyyyMMdd_HHmmss.bak"; the separator follows the folder (a Linux SQL Server
    /// in a container uses '/'). Characters other than letters, digits, '-' and '_' in the database name become '_'.
    /// </summary>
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

    private async Task<List<DatabaseUpdateRunDto>> LoadRecentRunsAsync(CancellationToken ct)
    {
        try
        {
            return await _db.DatabaseUpdateRuns.AsNoTracking()
                .OrderByDescending(r => r.StartedAtUtc)
                .Take(20)
                .Select(r => new DatabaseUpdateRunDto
                {
                    StartedAtUtc = r.StartedAtUtc,
                    DurationSeconds = (r.CompletedAtUtc - r.StartedAtUtc).TotalSeconds,
                    Trigger = r.Trigger,
                    Mode = r.Mode,
                    FromMigration = r.FromMigration,
                    ToMigration = r.ToMigration,
                    MigrationsApplied = r.MigrationsApplied,
                    Succeeded = r.Succeeded,
                    Error = r.Error,
                    PerformedBy = r.PerformedBy,
                    BackupFile = r.BackupFile
                })
                .ToListAsync(ct);
        }
        catch (Exception ex)
        {
            // The history table arrives with a migration; before that there is nothing to show.
            _logger.LogDebug(ex, "Database update history is not available yet.");
            return new List<DatabaseUpdateRunDto>();
        }
    }

    private async Task RecordRunAsync(DatabaseUpdateRun run, CancellationToken ct)
    {
        try
        {
            run.CompletedAtUtc = _clock.GetUtcNow().UtcDateTime;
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
