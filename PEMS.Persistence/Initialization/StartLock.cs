using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace PEMS.Persistence.Initialization;

/// <summary>How long a start waits for another instance that is starting on the same database (<see cref="StartLock"/>).</summary>
public sealed record StartLockOptions(TimeSpan Wait)
{
    public static readonly StartLockOptions Default = new(TimeSpan.FromMinutes(10));
}

/// <summary>
/// SCRUM-1359: one start at a time per database. The steps of a start (migrations, system definitions, module data, seeders, the cut-overs) are each
/// idempotent, but most of them read first and write after, so two instances that start together on one database could both find a row missing and both
/// write it (a duplicate definition stops the second start; a cut-over could carry a history twice). The lock is a SQL Server application lock owned by a
/// session of its own (<c>sp_getapplock</c>, resource <see cref="Resource"/>): the second instance waits until the first has finished, then runs the same
/// steps and finds everything applied. EF Core's own migration lock covers the migrations only. Not SQL Server, no connection string, or a server that
/// cannot be reached: no lock, the start goes on as before (the steps report the database themselves).
/// </summary>
public sealed class StartLock : IAsyncDisposable
{
    /// <summary>The lock resource; one name for every step of a start, so the steps of two instances never interleave.</summary>
    public const string Resource = "PEMS:start";

    public const string AcquireSql =
        "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Session', @LockTimeout = @timeout; SELECT @r;";

    public const string ReleaseSql = "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = N'Session';";

    private SqlConnection? _connection;
    private readonly ILogger? _logger;

    private StartLock(SqlConnection? connection, ILogger? logger)
    {
        _connection = connection;
        _logger = logger;
    }

    /// <summary>True while this instance holds the lock; false for the no-lock cases above.</summary>
    public bool Held => _connection is not null;

    /// <summary>
    /// What a return code of <c>sp_getapplock</c> means for the start: null when the lock is held (0: at once, 1: after waiting), else why it is not. Pure.
    /// </summary>
    public static string? Refusal(int code, TimeSpan wait) => code switch
    {
        0 or 1 => null,
        -1 => $"another instance has been starting on this database for more than {Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))} minute(s). "
            + "Wait until it has started (or stop it if it hangs), then start this one again; nothing was changed by this start.",
        -2 => "the wait for the start lock was cancelled; nothing was changed by this start.",
        -3 => "the wait for the start lock was chosen as a deadlock victim; start again, nothing was changed by this start.",
        _ => $"the start lock could not be taken (sp_getapplock returned {code}); nothing was changed by this start."
    };

    /// <summary>The lock of a context's database; no lock when it is not SQL Server (an in-memory world).</summary>
    public static Task<StartLock> AcquireAsync(DbContext db, StartLockOptions? options, ILogger? logger, CancellationToken ct = default)
        => AcquireAsync(db.Database.IsSqlServer() ? db.Database.GetConnectionString() : null, options, logger, ct);

    /// <summary>
    /// Waits for the lock and holds it until the result is disposed. Throws when another instance still holds it after the wait (<see cref="Refusal"/>): a
    /// start that went on without the lock would run its steps between the other one's.
    /// </summary>
    public static async Task<StartLock> AcquireAsync(string? connectionString, StartLockOptions? options, ILogger? logger, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return new StartLock(null, logger);
        var wait = (options ?? StartLockOptions.Default).Wait;

        // a connection of its own, outside the pool: a session lock lives as long as its session, and a pooled connection would be handed to someone else
        var builder = new SqlConnectionStringBuilder(connectionString) { Pooling = false };
        var connection = new SqlConnection(builder.ConnectionString);
        int code;
        try
        {
            await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            command.CommandText = AcquireSql;
            command.CommandTimeout = 0;   // the lock's own timeout decides
            command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = Resource });
            command.Parameters.Add(new SqlParameter("@timeout", SqlDbType.Int) { Value = (int)Math.Min(int.MaxValue, Math.Max(0, wait.TotalMilliseconds)) });
            code = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            await connection.DisposeAsync();
            logger?.LogWarning(ex, "The start lock could not be asked for (is the database reachable?); the start goes on without it.");
            return new StartLock(null, logger);
        }

        if (Refusal(code, wait) is { } refusal)
        {
            await connection.DisposeAsync();
            throw new InvalidOperationException("Start stopped: " + refusal);
        }
        if (code == 1) logger?.LogInformation("Start: another instance was starting on this database; this one waited for it and goes on now.");
        return new StartLock(connection, logger);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not { } connection) return;
        _connection = null;
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = ReleaseSql;
            command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = Resource });
            await command.ExecuteNonQueryAsync();
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            // the session ends with the connection below, and the lock with it
            _logger?.LogDebug(ex, "The start lock was not released by name; closing its connection releases it.");
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }
}
