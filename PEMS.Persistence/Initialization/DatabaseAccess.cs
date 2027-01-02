using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Checks;

namespace PEMS.Persistence.Initialization;

/// <summary>Lets the account of a Windows service into the database of its program.</summary>
public static class DatabaseAccess
{
    private const string Sql = """
        DECLARE @sql nvarchar(max), @user sysname;
        IF SUSER_ID(@account) IS NULL BEGIN SET @sql = N'CREATE LOGIN ' + QUOTENAME(@account) + N' FROM WINDOWS'; EXEC (@sql); END
        SELECT @user = name FROM sys.database_principals WHERE sid = SUSER_SID(@account);
        IF @user IS NULL BEGIN SET @sql = N'CREATE USER ' + QUOTENAME(@account) + N' FOR LOGIN ' + QUOTENAME(@account); EXEC (@sql); SET @user = @account; END
        IF @user <> N'dbo' BEGIN SET @sql = N'ALTER ROLE db_owner ADD MEMBER ' + QUOTENAME(@user); EXEC (@sql); END
        """;

    /// <summary>Makes the database when it is missing, then the login and the user. Runs as whoever calls it; a right that is missing is the error of the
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
        await command.ExecuteNonQueryAsync(ct);
    }
}
