using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PEMS.Persistence.Initialization;

namespace PEMS.Persistence.Recovery;

/// <summary>What SQL Server does for a backup: write one, read it back, restore it over the database or into the trial database.
/// The server itself reads and writes the files, with its own account; a path is a path of its machine.</summary>
public sealed class DatabaseBackup(string connectionString, int timeoutMinutes)
{
    private const int CannotOpenFile = 3201, InUse = 3101, InUseAlone = 5064, MayNotCreate = 262, MayNotRestore = 3110, Busy = 51000;
    // no right to make or open the trial database; no room on the drive of the server, as RESTORE and as Windows say it
    private static readonly int[] NoTrial = [MayNotCreate, MayNotRestore, 916, 5011, 3257, 1105, 5149, Busy];

    private readonly string _own = new SqlConnectionStringBuilder(connectionString).InitialCatalog;

    public Task<DatabaseFacts> FactsAsync(CancellationToken ct) => DatabaseFacts.ReadAsync(connectionString, ct);

    /// <summary>"&lt;folder&gt;&lt;sep&gt;&lt;database&gt;_&lt;label&gt;_yyyyMMdd_HHmmss.bak"; the separator follows the folder (a Linux SQL Server in a container uses
    /// '/'). Characters other than letters, digits, '-' and '_' in the database name become '_'.</summary>
    public static string FilePath(string folder, string database, string label, DateTime utcNow)
    {
        var separator = folder.Contains('/') && !folder.Contains('\\') ? '/' : '\\';
        var safeName = new string(database.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return folder.TrimEnd('/', '\\') + separator + string.Create(CultureInfo.InvariantCulture, $"{safeName}_{label}_{utcNow:yyyyMMdd_HHmmss}.bak");
    }

    /// <summary>The server refused the file itself: no such folder, or its account has no right there.</summary>
    public static bool IsNoPlace(SqlException ex) => Has(ex, CannotOpenFile);

    /// <summary>The backup folder of the server; SQL Server 2017 and older tell only their data folder.</summary>
    public async Task<string> OwnFolderAsync(CancellationToken ct)
        => await OneAsync<string>("SELECT CAST(COALESCE(SERVERPROPERTY('InstanceDefaultBackupPath'), SERVERPROPERTY('InstanceDefaultDataPath')) AS nvarchar(4000))", ct)
            is { Length: > 0 } folder ? folder : throw new InvalidOperationException(Say("database.backupFolderUnknown"));

    /// <summary>The bytes the rows take, about what a backup of them takes.</summary>
    public Task<long> SizeAsync(CancellationToken ct)
        => OneAsync<long>("SELECT ISNULL(SUM(CAST(FILEPROPERTY(name, 'SpaceUsed') AS bigint)), 0) * 8192 FROM sys.database_files WHERE type = 0", ct);

    /// <summary>The version of the program that installed last, and the last migration; null for what an old database does not know yet.</summary>
    public async Task<(string? Version, string? Migration)> ContentAsync(CancellationToken ct)
        => (await OneAsync<string>("IF OBJECT_ID(N'dbo.AppliedPackages') IS NOT NULL SELECT TOP (1) Version FROM dbo.AppliedPackages WHERE Kind = N'"
                + InstallRecord.Kind + "' ORDER BY AppliedPackageId DESC", ct),
            await OneAsync<string>("IF OBJECT_ID(N'dbo.__EFMigrationsHistory') IS NOT NULL SELECT MAX(MigrationId) FROM dbo.__EFMigrationsHistory", ct));

    /// <summary>When the update before the last one ended; null when there was none.</summary>
    public async Task<DateTime?> UpdateBeforeLastAsync(CancellationToken ct)
        => await OneAsync<DateTime?>("IF OBJECT_ID(N'dbo.DatabaseUpdateRuns') IS NOT NULL SELECT CompletedAtUtc FROM dbo.DatabaseUpdateRuns WHERE Succeeded = 1"
            + " ORDER BY DatabaseUpdateRunId DESC OFFSET 1 ROWS FETCH NEXT 1 ROWS ONLY", ct);

    /// <summary>A full copy that leaves the backup chain of the customer alone.</summary>
    public Task WriteAsync(string file, CancellationToken ct)
        => OnServerAsync("BACKUP DATABASE @database TO DISK = @file WITH COPY_ONLY, INIT, CHECKSUM", ct, ("@database", _own), ("@file", file));

    /// <summary>Reads the whole file again. False when this login may not ask for it, which needs the right to make databases; a file that is damaged throws.</summary>
    public async Task<bool> ReadBackAsync(string file, CancellationToken ct)
    {
        try
        {
            await OnServerAsync("RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM", ct, ("@file", file));
            return true;
        }
        catch (SqlException ex) when (Has(ex, MayNotCreate) || Has(ex, MayNotRestore)) { return false; }   // the answer: not allowed
    }

    /// <summary>Over the own database; everybody in it is put out first.</summary>
    public Task RestoreAsync(string file, CancellationToken ct) => RestoreOverAsync(_own, "", file, ct);

    private async Task RestoreOverAsync(string database, string moves, string file, CancellationToken ct)
    {
        for (var tries = 3; ; tries--)
            try
            {
                SqlConnection.ClearAllPools();
                await OnServerAsync($"""
                    IF EXISTS (SELECT 1 FROM sys.databases WHERE name = @database AND state = 0) ALTER DATABASE {Quoted(database)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    RESTORE DATABASE @database FROM DISK = @file WITH REPLACE, CHECKSUM{moves};
                    ALTER DATABASE {Quoted(database)} SET MULTI_USER;
                    """, ct, ("@database", database), ("@file", file));
                return;
            }
            catch (SqlException ex) when (tries > 1 && (Has(ex, InUse) || Has(ex, InUseAlone))) { await Task.Delay(TimeSpan.FromSeconds(2), ct); }   // somebody was faster
    }

    // ---- the trial database

    public string Trial => DatabaseFacts.TrialOf(_own);

    /// <summary>There is no trial database this login may use, or no room for the rows.</summary>
    public static bool IsNoTrial(SqlException ex) => NoTrial.Any(number => Has(ex, number));

    /// <summary>Restores the file into the trial database, does <paramref name="work"/> with its connection string and empties it again. One at a time, also
    /// among the processes of an update; what a cut left in it is written over.</summary>
    /// <param name="file">of the database as it is now: its parts have the names of the own ones.</param>
    public async Task<T> OnTrialAsync<T>(string file, Func<string, Task<T>> work, CancellationToken ct)
    {
        await using var held = await OpenAsync(_own, ct);
        await using var hold = Command(held, $"""
            DECLARE @got int;
            EXEC @got = sp_getapplock N'PEMS trial', N'Exclusive', N'Session', {timeoutMinutes * 60_000};
            IF @got < 0 THROW {Busy}, N'The trial database is in use.', 1;
            """);
        await hold.ExecuteNonQueryAsync(ct);
        await OnServerAsync($"IF DB_ID(@database) IS NULL CREATE DATABASE {Quoted(Trial)}", ct, ("@database", Trial));
        try
        {
            await RestoreOverAsync(Trial, await MovesAsync(ct), file, ct);
            return await work(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = Trial }.ConnectionString);
        }
        finally { await EmptyTrialAsync(); }
    }

    /// <summary>Each part goes where SQL Server itself puts the files of this database.</summary>
    private async Task<string> MovesAsync(CancellationToken ct)
    {
        await using var connection = await OpenAsync(_own, ct);
        await using var command = Command(connection, """
            SELECT name, file_id, type, CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000)), CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(4000))
              FROM sys.database_files
            """);
        await using var row = await command.ExecuteReaderAsync(ct);
        var moves = "";
        while (await row.ReadAsync(ct))
        {
            var (isLog, more) = (row.GetByte(2) == 1, row.GetInt32(1) is > 2 and var id ? $"_{id}" : "");
            moves += $", MOVE {Text(row.GetString(0))} TO {Text(row.GetString(isLog ? 4 : 3) + Trial + more + (isLog ? "_log.ldf" : ".mdf"))}";
        }
        return moves;
    }

    /// <summary>Not dropped: a login that only owns it could not make it again.</summary>
    private async Task EmptyTrialAsync()
    {
        if (await OneAsync<int?>($"SELECT CAST(state AS int) FROM sys.databases WHERE name = {Text(Trial)}", CancellationToken.None) != 0) return;   // no restore ended in it
        await using var connection = await OpenAsync(Trial, CancellationToken.None);
        await using var command = Command(connection, """
            DECLARE @sql nvarchar(max) = N'';
            SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(parent_object_id)) + N' DROP CONSTRAINT '
                + QUOTENAME(name) + N';' FROM sys.foreign_keys;
            SELECT @sql += N'DROP TABLE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.tables;
            EXEC (@sql);
            DBCC SHRINKDATABASE (0) WITH NO_INFOMSGS;
            """);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Ends when the server answers, whatever state the own database is in.</summary>
    public async Task WaitAsync(ILogger log, CancellationToken ct)
    {
        while (true)
            try
            {
                await OnServerAsync("SELECT 1", ct);
                return;
            }
            catch (SqlException ex)
            {
                log.LogWarning(ex, "The database server does not answer yet; it is asked again.");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
    }

    private async Task<T?> OneAsync<T>(string sql, CancellationToken ct)
    {
        await using var connection = await OpenAsync(_own, ct);
        await using var command = Command(connection, sql);
        return await command.ExecuteScalarAsync(ct) is { } value and not DBNull ? (T)value : default;
    }

    private async Task OnServerAsync(string sql, CancellationToken ct, params (string Name, string Value)[] values)
    {
        await using var connection = await OpenAsync("master", ct);
        await using var command = Command(connection, sql, values);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<SqlConnection> OpenAsync(string database, CancellationToken ct)
    {
        var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = database }.ConnectionString);
        try
        {
            await connection.OpenAsync(ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private SqlCommand Command(SqlConnection connection, string sql, params (string Name, string Value)[] values)
    {
        var command = new SqlCommand(sql, connection) { CommandTimeout = timeoutMinutes * 60 };
        foreach (var (name, value) in values) command.Parameters.Add(name, SqlDbType.NVarChar, name == "@database" ? 128 : 4000).Value = value;
        return command;
    }

    private static bool Has(SqlException ex, int number) => ex.Errors.Cast<SqlError>().Any(e => e.Number == number);
    private static string Quoted(string name) => "[" + name.Replace("]", "]]") + "]";
    private static string Text(string value) => "N'" + value.Replace("'", "''") + "'";
}
