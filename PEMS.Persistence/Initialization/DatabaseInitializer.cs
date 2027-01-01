using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Initialization;

/// <summary>Startup half of the code-first database: creates the database when missing and then lets <see cref="IDatabaseUpdateService"/> install (empty
/// database) or update (pending migrations). The same service backs the Admin "Database Update" page. Every step is idempotent.</summary>
public static class DatabaseInitializer
{
    /// <summary>Creates the target database when it is missing. Must run before anything else opens the connection (for example Hangfire's storage, which
    /// installs its own schema on configuration). A failure is logged and ignored: the database may already exist and the login may lack CREATE
    /// DATABASE.</summary>
    public static async Task EnsureDatabaseExistsAsync(
        string? connectionString, DatabaseInitializationOptions options, ILogger logger, CancellationToken ct = default)
    {
        if (!options.CreateIfMissing || string.IsNullOrWhiteSpace(connectionString))
            return;

        try
        {
            var target = new SqlConnectionStringBuilder(connectionString);
            var database = target.InitialCatalog;
            if (string.IsNullOrWhiteSpace(database))
                return;

            target.InitialCatalog = "master";
            target.ConnectTimeout = Math.Max(target.ConnectTimeout, 15);

            await using var connection = new SqlConnection(target.ConnectionString);
            await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            // a server that is too old gets no database: the checks before the first table name the reason
            command.CommandText =
                "IF DB_ID(@name) IS NULL AND (CAST(SERVERPROPERTY('ProductMajorVersion') AS int) >= @lowest OR SERVERPROPERTY('EngineEdition') IN (5, 8)) "
                + $"BEGIN DECLARE @sql nvarchar(400) = N'CREATE DATABASE ' + QUOTENAME(@name) + N' COLLATE {DatabaseChecks.Collation}'; EXEC (@sql); SELECT 1; END "
                + "ELSE SELECT 0;";
            command.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = database });
            command.Parameters.Add(new SqlParameter("@lowest", SqlDbType.Int) { Value = DatabaseChecks.LowestVersion });
            var created = Convert.ToInt32(await command.ExecuteScalarAsync(ct)) == 1;
            if (created)
                logger.LogInformation("Database '{Database}' did not exist and was created.", database);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not check/create the database before startup; continuing (it may already exist or the login lacks CREATE DATABASE).");
        }
    }

    /// <summary>Installs (first run) or updates (pending migrations) the tables, then what the definitions of this version bring. Returns what it did, in the
    /// words of the update service, for the start report. A database of a newer version, or with tables of its own, is not touched: that throws a <see
    /// cref="StartStopException"/>, as a database that cannot take this version does; a step that failed throws its message.</summary>
    public static async Task<string?> MigrateAsync(
        IServiceProvider services, DatabaseInitializationOptions options, ILogger logger, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var updater = scope.ServiceProvider.GetRequiredService<IDatabaseUpdateService>();
        var status = await updater.GetStatusAsync(ct);
        if (status.State == DatabaseSetupState.DatabaseNewerThanApplication) throw new StartStopException(StopReason.NewerDatabase, status.Summary);

        if (!options.MigrateOnStartup)
        {
            logger.LogInformation("Database:MigrateOnStartup is off; use the Admin > Database Update page or an external process.");
            if (status.State == DatabaseSetupState.UnmanagedSchema) return status.Summary;   // nothing is written before an administrator takes it up
            return "migrations not run at start (Database:MigrateOnStartup is off). "
                + await services.GetRequiredService<DefinitionInstall>().RunAsync(null, ct);
        }

        var result = await updater.ApplyAsync("Startup", null, ct);
        if (!result.Succeeded)
            throw result.StateBefore == DatabaseSetupState.UnmanagedSchema ? new StartStopException(StopReason.UnknownTables, result.Message)
                : result.Refused ? new StartStopException(StopReason.Database, result.Message)
                : new InvalidOperationException(result.Message);
        logger.LogInformation("Database: {Message}", result.Message);
        return result.Message;
    }
}
