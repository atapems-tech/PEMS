using PEMS.Persistence.Initialization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// P0.3: a throw-away database <c>PEMS_TEST_P03_&lt;12 hex&gt;</c> on the SQL Server Express of this machine. It gets all real migrations, and only the
/// database with exactly this name is dropped.
///
/// The guards; each throws before any CREATE or DROP:
///  1) the name matches ^PEMS_TEST_P03_[0-9A-F]{12}$ exactly, so never PEMSDB or another database;
///  2) the Data Source is the local SQLEXPRESS (localhost, ., (local) or the name of this machine) with Integrated Security, no password in the string;
///  3) the connected server has the MachineName of this machine and Edition = Express (SERVERPROPERTY);
///  4) no database of this name exists yet (what we did not make is not dropped).
/// P0.5: after the migration READ_COMMITTED_SNAPSHOT is set ON and read back (the server's default is OFF, PEMSDB has ON).
/// Without a safe server the test stops; it is not skipped.
/// </summary>
public sealed class DisposableSqlDatabase : IAsyncDisposable
{
    public const string Prefix = "PEMS_TEST_P03_";
    private static readonly Regex NameRule = new("^PEMS_TEST_P03_[0-9A-F]{12}$", RegexOptions.CultureInvariant);

    private readonly bool _created;

    private static readonly object AuditGate = new();

    /// <summary>P0.5: with the environment variable PEMS_TEST_DB_AUDIT_LOG set, each database made or dropped is written to that file by its exact name.</summary>
    private static void Audit(string action, string name, string? detail = null)
    {
        var path = Environment.GetEnvironmentVariable("PEMS_TEST_DB_AUDIT_LOG");
        if (string.IsNullOrWhiteSpace(path)) return;
        var tab = (char)9;
        try { lock (AuditGate) File.AppendAllText(path, $"{DateTime.Now:O}{tab}{action}{tab}{name}{tab}{detail}{Environment.NewLine}"); }
        catch { /* the audit never fails a test */ }
    }

    public string Name { get; }
    public string ConnectionString { get; }
    public string ServerName { get; }

    private DisposableSqlDatabase(string name, string connectionString, string serverName, bool created)
    {
        Name = name;
        ConnectionString = connectionString;
        ServerName = serverName;
        _created = created;
    }

    public static async Task<DisposableSqlDatabase> CreateAsync()
    {
        var name = Prefix + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        if (!NameRule.IsMatch(name)) throw new InvalidOperationException($"Refusing database name '{name}'.");

        var csb = new SqlConnectionStringBuilder(PemsDbContextFactory.ConnectionString);
        var host = csb.DataSource.Trim().ToLowerInvariant();
        var machine = Environment.MachineName.ToLowerInvariant();
        var allowedSources = new[] { "localhost\\sqlexpress", ".\\sqlexpress", "(local)\\sqlexpress", machine + "\\sqlexpress" };
        if (!allowedSources.Contains(host))
            throw new InvalidOperationException($"Refusing to run disposable-database tests: Data Source '{csb.DataSource}' is not the local SQLEXPRESS instance.");
        if (!csb.IntegratedSecurity)
            throw new InvalidOperationException("Refusing to run disposable-database tests: only Integrated Security connections are allowed.");

        var master = new SqlConnectionStringBuilder(csb.ConnectionString) { InitialCatalog = "master" }.ConnectionString;
        string serverName;
        await using (var conn = new SqlConnection(master))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"SELECT CAST(SERVERPROPERTY('MachineName') AS nvarchar(128)), CAST(SERVERPROPERTY('Edition') AS nvarchar(128)),
                                       CAST(SERVERPROPERTY('ServerName') AS nvarchar(128)), DB_ID(@n)";
            cmd.Parameters.AddWithValue("@n", name);
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) throw new InvalidOperationException("Could not identify the SQL Server instance.");
            var serverMachine = r.GetString(0);
            var edition = r.GetString(1);
            serverName = r.GetString(2);
            if (!string.Equals(serverMachine, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refusing to run disposable-database tests: the SQL Server instance is not on this machine.");
            if (!edition.Contains("Express", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refusing to run disposable-database tests: the SQL Server instance is not an Express edition.");
            if (!r.IsDBNull(3))
                throw new InvalidOperationException($"Refusing to run: database '{name}' already exists.");
        }

        Audit("CREATE_REQUESTED", name, serverName);
        var dbConnection = new SqlConnectionStringBuilder(csb.ConnectionString) { InitialCatalog = name }.ConnectionString;
        var db = new DisposableSqlDatabase(name, dbConnection, serverName, created: true);
        try
        {
            await MigratedDatabaseCopy.RestoreAsync(master, name, () => db.NewContext());
            await using (var ctx = db.NewContext())
            {
                await ctx.Database.MigrateAsync();      // the real history of migrations, not EnsureCreated
                if (!string.Equals(ctx.Database.GetDbConnection().Database, name, StringComparison.Ordinal))
                    throw new InvalidOperationException("Unexpected database after migration.");
            }

            // P0.5: READ_COMMITTED_SNAPSHOT is set ON here (as in PEMSDB), whatever the server's default is. Only the database made here changes (its name is
            // checked), and ROLLBACK IMMEDIATE ends only sessions of this database.
            SqlConnection.ClearPool(new SqlConnection(dbConnection));
            await using (var conn = new SqlConnection(master))
            {
                await conn.OpenAsync();
                await using var alter = conn.CreateCommand();
                alter.CommandText = $"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE";
                await alter.ExecuteNonQueryAsync();
            }
            if (!await db.IsRcsiOnAsync())
                throw new InvalidOperationException($"Disposable database '{name}' does not have READ_COMMITTED_SNAPSHOT ON after setup.");
            Audit("CREATED", name, "migrations applied; READ_COMMITTED_SNAPSHOT=ON verified");
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
        return db;
    }

    /// <summary>A context with the settings of production (EnableRetryOnFailure) or a test strategy; interceptors are optional.</summary>
    public PEMSDbContext NewContext(IEnumerable<IInterceptor>? interceptors = null, Func<ExecutionStrategyDependencies, IExecutionStrategy>? strategy = null)
    {
        var builder = new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(ConnectionString, o =>
        {
            if (strategy != null) o.ExecutionStrategy(strategy);
            else o.EnableRetryOnFailure();
        });
        builder.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        if (interceptors != null) builder.AddInterceptors(interceptors);
        return new PEMSDbContext(builder.Options);
    }

    /// <summary>The same database with the tables only definitions use (<see cref="TestTables"/>).</summary>
    public PEMSDbContext NewTables() => new TestTables(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task<List<T>> QueryAsync<T>(string sql, Func<SqlDataReader, T> map, params (string Name, object Value)[] parameters)
    {
        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in parameters) cmd.Parameters.AddWithValue(n, v);
        var rows = new List<T>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) rows.Add(map(r));
        return rows;
    }

    /// <summary>The real READ_COMMITTED_SNAPSHOT of this database (sys.databases).</summary>
    public async Task<bool> IsRcsiOnAsync()
        => (await QueryAsync("SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = DB_NAME()", r => r.GetBoolean(0))).Single();

    public async Task<int> ScalarIntAsync(string sql, params (string Name, object Value)[] parameters)
        => (await QueryAsync(sql, r => r.GetInt32(0), parameters)).Single();

    public async ValueTask DisposeAsync()
    {
        if (!_created) return;
        if (!NameRule.IsMatch(Name)) return;      // a second guard: no name outside the pattern is ever dropped

        SqlConnection.ClearAllPools();
        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" }.ConnectionString;
        await using var c = new SqlConnection(master);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"IF DB_ID(@n) IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END"
            + $"; DROP DATABASE IF EXISTS [{DatabaseFacts.TrialOf(Name)}]";   // a backup or a trial of the test makes it
        cmd.Parameters.AddWithValue("@n", Name);
        await cmd.ExecuteNonQueryAsync();
        Audit("DROPPED", Name);
    }
}
