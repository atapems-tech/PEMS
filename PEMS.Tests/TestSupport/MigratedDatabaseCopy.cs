using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1510: an empty database with every migration applied, made once and copied for each test that needs one of its own (a restore takes seconds, the migrations half a minute).
/// The copy names the build of the migrations it was made from, so a changed migration makes a new one; the caller still runs the migrations, which then find nothing to do.
/// </summary>
internal static class MigratedDatabaseCopy
{
    private const string File = "PEMS_TEST_MIGRATED.bak";   // in the backup folder of the local test server
    private static readonly string Build = string.Join(' ', new[] { "PEMS.Migrations", "PEMS.Persistence" }.Select(name => Assembly.Load(name).ManifestModule.ModuleVersionId.ToString("N")));

    /// <summary>Makes the database <paramref name="name"/> from the copy; the first caller of a build makes the copy from it.</summary>
    public static async Task RestoreAsync(string master, string name, Func<PEMSDbContext> open)
    {
        await using var conn = new SqlConnection(master);
        await conn.OpenAsync();
        await RunAsync(conn, "EXEC sp_getapplock @Resource = 'PEMS_TEST_MIGRATED', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 300000");   // one test run at a time looks and makes
        if (await BuildOfCopyAsync(conn) != Build)
        {
            await using (var context = open()) await context.Database.MigrateAsync();
            await RunAsync(conn, $"BACKUP DATABASE [{name}] TO DISK = '{File}' WITH INIT, FORMAT, COPY_ONLY, DESCRIPTION = '{Build}'");
            return;
        }
        var moves = new List<string>();
        foreach (var (logical, isLog) in await FilesAsync(conn)) moves.Add($"MOVE '{logical}' TO '{await FolderAsync(conn, isLog)}{name}{(isLog ? "_log.ldf" : ".mdf")}'");
        await RunAsync(conn, $"RESTORE DATABASE [{name}] FROM DISK = '{File}' WITH {string.Join(", ", moves)}");
    }   // closing the connection gives the lock back

    /// <summary>The build the copy was made from, or null when there is no copy yet.</summary>
    private static async Task<string?> BuildOfCopyAsync(SqlConnection conn)
    {
        try
        {
            await using var reader = await Command(conn, $"RESTORE HEADERONLY FROM DISK = '{File}'").ExecuteReaderAsync();
            return await reader.ReadAsync() ? reader["BackupDescription"] as string : null;
        }
        catch (SqlException ex) when (ex.Errors.Cast<SqlError>().Any(e => e.Number is 3201)) { return null; }   // the file is not there
    }

    private static async Task<List<(string Logical, bool IsLog)>> FilesAsync(SqlConnection conn)
    {
        var files = new List<(string, bool)>();
        await using var reader = await Command(conn, $"RESTORE FILELISTONLY FROM DISK = '{File}'").ExecuteReaderAsync();
        while (await reader.ReadAsync()) files.Add(((string)reader["LogicalName"], (string)reader["Type"] == "L"));
        return files;
    }

    private static async Task<string> FolderAsync(SqlConnection conn, bool log)
        => (string)(await Command(conn, $"SELECT CAST(SERVERPROPERTY('{(log ? "InstanceDefaultLogPath" : "InstanceDefaultDataPath")}') AS nvarchar(400))").ExecuteScalarAsync())!;

    private static async Task RunAsync(SqlConnection conn, string sql)
    {
        await using var command = Command(conn, sql);
        await command.ExecuteNonQueryAsync();
    }

    private static SqlCommand Command(SqlConnection conn, string sql) => new(sql, conn) { CommandTimeout = 300 };
}
