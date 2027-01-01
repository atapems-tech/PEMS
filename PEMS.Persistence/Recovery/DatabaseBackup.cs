using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PEMS.Persistence.Initialization;

namespace PEMS.Persistence.Recovery;

/// <summary>What SQL Server does for a backup: write one, read it back, restore it over the database or beside it under another name, drop that one again.
/// The server itself reads and writes the files, with its own account; a path is a path of its machine.</summary>
public sealed class DatabaseBackup(string connectionString, int timeoutMinutes)
{
    private const int CannotOpenFile = 3201, InUse = 3101, InUseAlone = 5064, MayNotCreate = 262, MayNotRestore = 3110;
    private const string CopyMark = "_trial_";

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

    /// <summary>Reads the whole file again. False when this login may not ask for it; a file that is damaged throws.</summary>
    public async Task<bool> ReadBackAsync(string file, CancellationToken ct)
    {
        try
        {
            await OnServerAsync("RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM", ct, ("@file", file));
            return true;
        }
        catch (SqlException ex) when (Has(ex, MayNotCreate) || Has(ex, MayNotRestore)) { return false; }   // the answer: not allowed
    }

    /// <summary>A restore over a database that exists needs the role dbcreator or its owner; <c>db_owner</c> does not count, because the server reads the
    /// members of that role in the database itself.</summary>
    public async Task<bool> MayRestoreAsync(CancellationToken ct)
        => await OneAsync<int>("SELECT CASE WHEN IS_SRVROLEMEMBER('dbcreator') = 1 OR IS_SRVROLEMEMBER('sysadmin') = 1 OR EXISTS"
            + " (SELECT 1 FROM sys.databases WHERE database_id = DB_ID() AND owner_sid = SUSER_SID()) THEN 1 ELSE 0 END", ct) == 1;

    /// <summary>Over the own database; everybody in it is put out first.</summary>
    public async Task RestoreAsync(string file, CancellationToken ct)
    {
        for (var tries = 3; ; tries--)
            try
            {
                SqlConnection.ClearAllPools();
                await OnServerAsync($"""
                    IF EXISTS (SELECT 1 FROM sys.databases WHERE name = @database AND state = 0) ALTER DATABASE {Quoted(_own)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    RESTORE DATABASE @database FROM DISK = @file WITH REPLACE, CHECKSUM;
                    ALTER DATABASE {Quoted(_own)} SET MULTI_USER;
                    """, ct, ("@database", _own), ("@file", file));
                return;
            }
            catch (SqlException ex) when (tries > 1 && (Has(ex, InUse) || Has(ex, InUseAlone))) { await Task.Delay(TimeSpan.FromSeconds(2), ct); }   // somebody was faster
    }

    /// <summary>Restores the file into a new database beside the own one and returns its name.</summary>
    public async Task<string> RestoreCopyAsync(string file, CancellationToken ct)
    {
        var name = _own + CopyMark + Guid.NewGuid().ToString("N")[..8];
        var (data, log) = (await OneAsync<string>("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000))", ct) ?? "",
            await OneAsync<string>("SELECT CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(4000))", ct) ?? "");
        var moves = (await PartsAsync(file, ct)).Select((part, place) =>
            $"MOVE {Text(part.Name)} TO {Text((part.IsLog ? log : data) + $"{name}_{place}" + (part.IsLog ? ".ldf" : ".mdf"))}");
        await OnServerAsync($"RESTORE DATABASE @database FROM DISK = @file WITH CHECKSUM, {string.Join(", ", moves)}", ct, ("@database", name), ("@file", file));
        return name;
    }

    /// <summary>Only a name <see cref="RestoreCopyAsync"/> gave; any other one is refused.</summary>
    public Task DropCopyAsync(string name, CancellationToken ct)
    {
        if (!name.StartsWith(_own + CopyMark, StringComparison.Ordinal)) throw new ArgumentException($"{name} is not a copy that was made to try something.", nameof(name));
        SqlConnection.ClearAllPools();
        return OnServerAsync($"""
            IF DB_ID(@database) IS NULL RETURN;
            IF EXISTS (SELECT 1 FROM sys.databases WHERE name = @database AND state = 0) ALTER DATABASE {Quoted(name)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE {Quoted(name)};
            """, ct, ("@database", name));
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

    private async Task<List<(string Name, bool IsLog)>> PartsAsync(string file, CancellationToken ct)
    {
        await using var connection = await OpenAsync("master", ct);
        await using var command = Command(connection, "RESTORE FILELISTONLY FROM DISK = @file", ("@file", file));
        await using var row = await command.ExecuteReaderAsync(ct);
        var parts = new List<(string, bool)>();
        while (await row.ReadAsync(ct)) parts.Add((row.GetString(row.GetOrdinal("LogicalName")), row.GetString(row.GetOrdinal("Type")) == "L"));
        return parts;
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
