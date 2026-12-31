using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// Two kinds of test context: in memory for logic without raw SQL, and a real SQL Server for NumberingService, whose "UPDATE ... OUTPUT" neither the
/// memory database nor SQLite supports.
/// </summary>
public static class PemsDbContextFactory
{
    public static PEMSDbContext CreateInMemory(string databaseName)
    {
        var options = new DbContextOptionsBuilder<PEMSDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))   // a service that writes in one transaction (RecordTransaction) runs here too; the store has none
            .Options;

        return new TestTables(options);
    }

    // Data-integrity rule: the regression suite NEVER touches the shared development database (PEMSDB).
    // Tests that need a real SQL Server use a dedicated regression database that is dropped and re-created from the real
    // migration history once per test process (so test master data - departments, employees, documents - never accumulates
    // in the development/master-data database). Override the server/database with PEMS_TEST_CONNECTION; pointing it at
    // PEMSDB is refused unless PEMS_TEST_ALLOW_SHARED_DB=1 is set explicitly.
    public const string RegressionDatabaseName = "PEMSDB_RegressionTest";

    private const string DefaultConnection =
        "Server=localhost\\SQLEXPRESS;Database=" + RegressionDatabaseName + ";Trusted_Connection=True;TrustServerCertificate=True";

    public static string ConnectionString =>
        Environment.GetEnvironmentVariable("PEMS_TEST_CONNECTION") ?? DefaultConnection;

    private static readonly object RegressionGate = new();
    private static bool _regressionReady;

    /// <summary>Drops and re-creates the regression database once per test process (real migrations, no seed). Thread-safe.</summary>
    public static void EnsureRegressionDatabase()
    {
        lock (RegressionGate)
        {
            if (_regressionReady) return;
            var csb = new SqlConnectionStringBuilder(ConnectionString);
            if (string.Equals(csb.InitialCatalog, "PEMSDB", StringComparison.OrdinalIgnoreCase)
                && Environment.GetEnvironmentVariable("PEMS_TEST_ALLOW_SHARED_DB") != "1")
                throw new InvalidOperationException(
                    "Refusing to run regression tests against the shared development database 'PEMSDB'. " +
                    "Use the default isolated database or set PEMS_TEST_CONNECTION to another database " +
                    "(PEMS_TEST_ALLOW_SHARED_DB=1 overrides this guard deliberately).");

            var options = new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(csb.ConnectionString).Options;
            using (var ctx = new PEMSDbContext(options))
            {
                ctx.Database.EnsureDeleted();
                ctx.Database.Migrate();
            }
            using (var tables = new TestTables(options)) RegressionBaselineData.Seed(tables);
            _regressionReady = true;
        }
    }

    /// <summary>
    /// Throws a clear exception when there is no SQL Server, so a test never passes or is skipped in silence.
    /// </summary>
    public static PEMSDbContext CreateSqlServerOrThrow()
    {
        try
        {
            var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
            using var conn = new SqlConnection(master.ConnectionString);
            conn.Open();
            EnsureRegressionDatabase();
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "این تست به یک SQL Server واقعی نیاز دارد (چون NumberingService از T-SQL خام " +
                "UPDATE...OUTPUT استفاده می‌کند که InMemory/SQLite پشتیبانی نمی‌کنند). " +
                $"اتصال به '{ConnectionString}' ناموفق بود - متغیر محیطی PEMS_TEST_CONNECTION را " +
                "تنظیم کنید یا مطمئن شوید SQL Server dev در دسترس است.", ex);
        }

        var options = new DbContextOptionsBuilder<PEMSDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;

        return new TestTables(options);
    }

    /// <summary>
    /// An isolated SQL Server database for a real race on a unique number, never the shared PEMSDB: the same server (localhost\SQLEXPRESS or
    /// PEMS_TEST_CONNECTION) with another InitialCatalog and the real migrations, because EnsureCreated may leave out unique indexes.
    /// </summary>
    public static PEMSDbContext CreateIsolatedSqlServerOrThrow(string isolatedDatabaseName)
    {
        var masterBuilder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(ConnectionString)
        {
            InitialCatalog = "master"
        };

        try
        {
            using var conn = new SqlConnection(masterBuilder.ConnectionString);
            conn.Open();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "این تست به یک SQL Server واقعی نیاز دارد تا یک دیتابیس ایزوله برای تست Race بسازد. " +
                $"اتصال به master روی '{masterBuilder.DataSource}' ناموفق بود.", ex);
        }

        var isolatedBuilder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(ConnectionString)
        {
            InitialCatalog = isolatedDatabaseName
        };

        var options = new DbContextOptionsBuilder<PEMSDbContext>()
            .UseSqlServer(isolatedBuilder.ConnectionString)
            .Options;

        using (var ctx = new PEMSDbContext(options)) ctx.Database.Migrate();
        return new TestTables(options);
    }
}
