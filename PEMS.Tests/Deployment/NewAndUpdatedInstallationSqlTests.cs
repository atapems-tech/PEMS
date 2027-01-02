using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Persistence.Initialization;
using PEMS.Tests.TestSupport;
using PEMS.Web.Configuration;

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
        var master = ThrowawaySqlServer.ServerConnection();
        var (freshName, updatedName) = (ThrowawaySqlServer.NewName("PEMS_NewTest_"), ThrowawaySqlServer.NewName("PEMS_UpdatedTest_"));
        var (fresh, updated) = (ThrowawaySqlServer.DatabaseConnection(master, freshName), ThrowawaySqlServer.DatabaseConnection(master, updatedName));
        var data = Directory.CreateTempSubdirectory("pems-data-");   // the files of both programs, outside the source
        try
        {
            foreach (var database in new[] { fresh, updated })   // as the program makes one: with its own collation
                await DatabaseInitializer.EnsureDatabaseExistsAsync(database, new DatabaseInitializationOptions(), NullLogger.Instance);
            await DatabaseUpgradePathSqlTests.BringToReleaseAsync(updated, SupportedReleases.Load()[0]);
            await StartAsync(updated, data.FullName);
            await StartAsync(fresh, data.FullName);

            Assert.Empty(SqlSchemaSnapshot.Diff(await SqlSchemaSnapshot.ReadAsync(fresh), await SqlSchemaSnapshot.ReadAsync(updated)).Take(40));
            var (one, other) = (await RowsAsync(fresh), await RowsAsync(updated));
            Assert.True(one["dbo.Definitions"].Rows > 0);
            Assert.Empty(one.Keys.Union(other.Keys).Where(table => !History.Any(h => table.StartsWith(h, StringComparison.Ordinal)))
                .SelectMany(table => Different(table, one.GetValueOrDefault(table), other.GetValueOrDefault(table))).Order(StringComparer.Ordinal).Take(40));
        }
        finally
        {
            foreach (var name in new[] { freshName, updatedName }) await ThrowawaySqlServer.DropAsync(master, name);
            try { data.Delete(recursive: true); } catch (IOException) { }   // the log of this process is still open
        }
    }

    private static async Task StartAsync(string connection, string data)
    {
        await using var program = new WebApplicationFactory<Program>();
        await using var on = program.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:PEMSConnection", connection).UseSetting("Database:MigrateOnStartup", "true")
            .UseSetting(DataFolders.Setting, data));
        on.Opened();
    }

    private static async Task<Dictionary<string, TableFingerprints.Table>> RowsAsync(string connection)
    {
        await using var open = new SqlConnection(connection);
        await open.OpenAsync();
        return await TableFingerprints.ReadAsync(open, byRow: false);
    }

    /// <summary>The numbers and stamps the database gives out and the moments of the work are its own; everything else is the product's.</summary>
    private static IEnumerable<string> Different(string table, TableFingerprints.Table? one, TableFingerprints.Table? other)
    {
        if (one is null || other is null) return [$"{table}: only in {(one is null ? "the updated" : "the new")} one"];
        if (one.Rows != other.Rows) return [$"{table}: {one.Rows} rows new, {other.Rows} updated"];
        return one.Columns.Where(c => c.Key != "ConcurrencyStamp" && !c.Key.EndsWith("Id", StringComparison.OrdinalIgnoreCase) && !c.Value.Type.StartsWith("date", StringComparison.Ordinal)
                && !c.Value.Type.StartsWith("uniqueidentifier", StringComparison.Ordinal) && other.Columns.GetValueOrDefault(c.Key).Checksum != c.Value.Checksum)
            .Select(c => $"{table}.{c.Key}: other values");
    }
}
