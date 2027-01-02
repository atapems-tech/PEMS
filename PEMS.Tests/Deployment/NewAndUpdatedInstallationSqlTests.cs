using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Persistence.Initialization;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-1563. Heavy: a new installation and one updated from the oldest supported release are started by the whole program, and hold the same: tables, definitions and the rows the
/// product begins with. Both databases are made for this test.</summary>
[Trait("Category", "DbUpgrade")]
public sealed class NewAndUpdatedInstallationSqlTests
{
    // what tells the way here, not the state: the records of the updates, the log, and the queue of the jobs
    private static readonly string[] History = ["dbo.__EFMigrationsHistory", "dbo.DatabaseUpdateRuns", "dbo.AppliedPackages", "dbo.AuditLogs", "HangFire."];

    [Fact]
    public async Task Both_hold_the_same_tables_definitions_and_starting_rows()
    {
        await using var fresh = await DisposableSqlDatabase.CreateAsync();
        var (master, name) = (ThrowawaySqlServer.ServerConnection(), ThrowawaySqlServer.NewName("PEMS_UpdatedTest_"));
        var updated = ThrowawaySqlServer.DatabaseConnection(master, name);
        try
        {
            await DatabaseInitializer.EnsureDatabaseExistsAsync(updated, new DatabaseInitializationOptions(), NullLogger.Instance);
            await DatabaseUpgradePathSqlTests.BringToReleaseAsync(updated, SupportedReleases.Load()[0]);
            await StartAsync(updated);
            await StartAsync(fresh.ConnectionString);

            Assert.Empty(SqlSchemaSnapshot.Diff(await SqlSchemaSnapshot.ReadAsync(fresh.ConnectionString), await SqlSchemaSnapshot.ReadAsync(updated)).Take(40));
            var (one, other) = (await RowsAsync(fresh.ConnectionString), await RowsAsync(updated));
            Assert.True(one["dbo.Definitions"].Rows > 0);
            Assert.Empty(one.Keys.Union(other.Keys).Where(table => !History.Any(h => table.StartsWith(h, StringComparison.Ordinal)))
                .SelectMany(table => Different(table, one.GetValueOrDefault(table), other.GetValueOrDefault(table))).Order(StringComparer.Ordinal).Take(40));
        }
        finally { await ThrowawaySqlServer.DropAsync(master, name); }
    }

    private static async Task StartAsync(string connection)
    {
        await using var program = new WebApplicationFactory<Program>();
        await using var on = program.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:PEMSConnection", connection).UseSetting("Database:MigrateOnStartup", "true"));
        on.Opened();
    }

    private static async Task<Dictionary<string, TableFingerprints.Table>> RowsAsync(string connection)
    {
        await using var open = new SqlConnection(connection);
        await open.OpenAsync();
        return await TableFingerprints.ReadAsync(open, byRow: false);
    }

    /// <summary>The numbers the database gives out and the moments of the work are its own; everything else is the product's.</summary>
    private static IEnumerable<string> Different(string table, TableFingerprints.Table? one, TableFingerprints.Table? other)
    {
        if (one is null || other is null) return [$"{table}: only in {(one is null ? "the updated" : "the new")} one"];
        if (one.Rows != other.Rows) return [$"{table}: {one.Rows} rows new, {other.Rows} updated"];
        return one.Columns.Where(c => !c.Key.EndsWith("Id", StringComparison.OrdinalIgnoreCase) && !c.Value.Type.StartsWith("date", StringComparison.Ordinal)
                && !c.Value.Type.StartsWith("uniqueidentifier", StringComparison.Ordinal) && other.Columns.GetValueOrDefault(c.Key).Checksum != c.Value.Checksum)
            .Select(c => $"{table}.{c.Key}: other values");
    }
}
