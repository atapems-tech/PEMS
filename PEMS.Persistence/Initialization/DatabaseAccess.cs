using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Checks;

namespace PEMS.Persistence.Initialization;

/// <summary>Gives the account of a Windows service the two databases of its program: its own, and the one an update is tried in. It owns both, because only an owner
/// may restore into a database, and gets no right on the server.</summary>
public static class DatabaseAccess
{
    private const string Sql = """
        DECLARE @sql nvarchar(max), @user sysname;
        IF SUSER_ID(@account) IS NULL BEGIN SET @sql = N'CREATE LOGIN ' + QUOTENAME(@account) + N' FROM WINDOWS'; EXEC (@sql); END
        IF DB_ID(@trial) IS NULL BEGIN SET @sql = N'CREATE DATABASE ' + QUOTENAME(@trial); EXEC (@sql); END
        SELECT @user = name FROM sys.database_principals WHERE sid = SUSER_SID(@account) AND name <> N'dbo';
        IF @user IS NOT NULL   -- an owner cannot be a user of the database too
        BEGIN
            SET @sql = N'';
            SELECT @sql += N'ALTER AUTHORIZATION ON SCHEMA::' + QUOTENAME(name) + N' TO dbo;' FROM sys.schemas WHERE principal_id = USER_ID(@user);
            SET @sql += N'DROP USER ' + QUOTENAME(@user);
            EXEC (@sql);
        END
        SET @sql = N'';
        SELECT @sql += N'ALTER AUTHORIZATION ON DATABASE::' + QUOTENAME(name) + N' TO ' + QUOTENAME(@account) + N';'
          FROM sys.databases WHERE name IN (DB_NAME(), @trial) AND owner_sid <> SUSER_SID(@account);
        EXEC (@sql);
        """;

    /// <summary>Makes what is missing of the databases and the login. Runs as whoever calls it; a right that is missing is the error of the
    /// server.</summary>
    /// <param name="service">the account on this machine; another server knows the machine itself instead.</param>
    public static async Task LetInAsync(string connectionString, string service, CancellationToken ct)
    {
        await DatabaseInitializer.EnsureDatabaseExistsAsync(connectionString, new DatabaseInitializationOptions { CreateIfMissing = true }, NullLogger.Instance, ct);
        var facts = await DatabaseFacts.ReadAsync(connectionString, ct);
        if (!facts.MayOpen)
            throw new InvalidOperationException(ServerCheck.Refusal(DatabaseChecks.Of(facts, backup: false)) ?? $"The database {facts.Database} could not be made.");
        var here = facts.Machine.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand(Sql, connection);
        command.Parameters.AddWithValue("@account", here ? service : $"{Environment.UserDomainName}\\{Environment.MachineName}$");
        command.Parameters.AddWithValue("@trial", DatabaseFacts.TrialOf(facts.Database));
        await command.ExecuteNonQueryAsync(ct);
    }
}
