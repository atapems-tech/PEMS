using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-471 on real SQL Server (an isolated database migrated with the real history): the filtered unique index is the final
/// guard that one source has at most one live pre-procurement item, also when two buyers or two clicks race.
/// </summary>
public class PreProcurementSqlTests
{
    private const string DbName = "PEMSDB_PreProcurementSqlTest";

    private static Task<int> AddAsync(PEMSDbContext ctx, int sourceId, string status = "Open") => ctx.Database.ExecuteSqlAsync($"""
        INSERT INTO ProcurementDemands (SourceType, SourceId, Description, Quantity, Status, RaisedAt)
        VALUES ('WorkOrderDirectPurchase', {sourceId}, 'SQL test', 1, {status}, SYSDATETIME())
        """);

    [Fact]
    public async Task A_second_live_item_for_the_same_source_is_refused_by_the_database_but_a_dismissed_one_is_not()
    {
        var sourceId = Random.Shared.Next(1_000_000, int.MaxValue);
        await using (var ctx = PemsDbContextFactory.CreateIsolatedSqlServerOrThrow(DbName))
        {
            await AddAsync(ctx, sourceId, "Dismissed");
            await AddAsync(ctx, sourceId);                                   // one dismissed + one live: allowed
        }

        await using (var ctx = PemsDbContextFactory.CreateIsolatedSqlServerOrThrow(DbName))
        {
            await Assert.ThrowsAsync<SqlException>(() => AddAsync(ctx, sourceId, "Converted"));   // a second live one: refused
        }

        await using (var ctx = PemsDbContextFactory.CreateIsolatedSqlServerOrThrow(DbName))
        {
            Assert.Equal(1, await ctx.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS Value FROM ProcurementDemands WHERE SourceId = {sourceId} AND Status IN ('Open', 'Converted', 'Accepted')
                """).SingleAsync());
        }
    }
}
