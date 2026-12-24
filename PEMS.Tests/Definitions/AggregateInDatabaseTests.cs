using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1384: the aggregates group in the database, over every row the reader may see; <c>maxRows</c> is the most groups and is never a silent cut of the rows.</summary>
public sealed class AggregateInDatabaseTests
{
    [Fact]
    public void A_record_aggregate_groups_inside_the_rows_the_reader_may_see()
    {
        var sql = RecordAggregateSql.Of(["[status]", "[hours]", "CAST(CASE WHEN [late] = @p2 THEN 1 ELSE 0 END AS bit)"], "[mod].[job] WHERE ([owner] = @p1)", [RecordAggregateSql.GroupKey.Plain],
            [new("count", null, null), new("count", null, 2), new("sum", 1, 2), new("avg", 1, null)]);
        Assert.Equal("SELECT TOP (@p0) CASE WHEN DATALENGTH(c0) > 0 THEN c0 END, COUNT(*), COUNT(CASE WHEN c2 = 1 THEN 1 END), SUM(CASE WHEN c2 = 1 THEN c1 END * CAST(1 AS decimal(1, 0))), AVG(CAST(c1 AS float))"
            + " FROM (SELECT [status] AS c0, [hours] AS c1, CAST(CASE WHEN [late] = @p2 THEN 1 ELSE 0 END AS bit) AS c2 FROM [mod].[job] WHERE ([owner] = @p1)) AS r GROUP BY CASE WHEN DATALENGTH(c0) > 0 THEN c0 END;", sql);
        Assert.Equal("SELECT TOP (@p0) COUNT(*) FROM (SELECT 1 AS c0 FROM [mod].[job]) AS r;", RecordAggregateSql.Of([], "[mod].[job]", [], [new("count", null, null)]));
        Assert.EndsWith("GROUP BY DATEFROMPARTS(YEAR(c0), MONTH(c0), 1);", RecordAggregateSql.Of(["[on]"], "[mod].[job]", [RecordAggregateSql.GroupKey.Month], [new("count", null, null)]), StringComparison.Ordinal);
    }

    [Fact]
    public void One_row_per_group_gives_the_measures_as_they_are_and_a_month_without_rows_counts_0()
    {
        AggregateMeasure[] measures = [Measure("count", 1), Measure("sum", 2), Measure("avg", 3), Measure("countDistinct", 4)];
        var row = Assert.Single(EntityAggregateProvider.Aggregate([["Open", 120000, 7.5m, 2.12345678d, 3]], "status", measures));
        Assert.Equal(((object)120000, (object)7.5m, (object)2.123457m, (object)3), (row["count"]!, row["sum"]!, row["avg"]!, row["countDistinct"]!));
        var months = EntityAggregateProvider.Months([[new DateTime(2026, 1, 1), 5, 1m, 1d, 1]], "month", measures, 2, new DateTime(2026, 2, 3));
        Assert.Equal([5, 0], months.Select(m => (int)m["count"]!));
        Assert.Null(months[1]["sum"]);
    }

    private static AggregateMeasure Measure(string function, int index) => AggregateMeasure.Grouped(new() { ["name"] = function, ["fn"] = function }, index);

    [Fact]
    public void An_entity_aggregate_is_one_grouped_query_over_the_rows_of_the_scope()
    {
        using var db = new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer("Server=none;Database=none").Options);
        Expression<Func<WorkOrder, bool>> open = w => w.Status == "Open";
        var sql = EntityGroups.Query(db.Set<WorkOrder>().Where(w => w.AssignedTeamId == 7), "Priority", false,
            [new("count", null, null, null), new("count", null, null, open), new("sum", "DowntimeHours", null, open), new("avg", "CompletionDate", "CreatedDate", null)]).ToQueryString();
        Assert.Contains("GROUP BY", sql, StringComparison.Ordinal);
        Assert.Contains("[AssignedTeamId] = 7", sql, StringComparison.Ordinal);
        Assert.Contains("SUM(CASE", sql, StringComparison.Ordinal);
        Assert.Contains("DATEDIFF(minute", sql, StringComparison.Ordinal);
        Assert.Contains("DATEPART(month", EntityGroups.Query(db.Set<WorkOrder>(), "CreatedDate", true, [new("count", null, null, null)]).ToQueryString(), StringComparison.Ordinal);
    }

    [Fact]
    public void More_groups_than_maxRows_are_refused()
    {
        EntityGroups.Refuse(5, 5);
        Assert.Throws<GridQueryException>(() => EntityGroups.Refuse(6, 5));
    }
}
