using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Domain.Common;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2c, Vdr leftovers), the generic engine inputs of guideline 15 (section "Wave 2c as built"): the SQL form of addWorkingDays, an expression in an exists, a child pick,
/// a days measure, a distinct count and a default sort with a limit of an aggregate. Pure parts; synthetic slugs only.
/// </summary>
public sealed class EngineGapsWave2cTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Add_working_days_has_a_database_form_with_a_fixed_day_off_only()
    {
        var (sql, _) = ExpressionCompiler.Compile("addWorkingDays(row['issued'], 10) < now()", ["row"]).ToSql(n => ("[" + n + "]", false), new DateTime(2026, 12, 19, 8, 0, 0));
        Assert.Contains("DATEADD(day", sql);
        Assert.Contains("(4 - (DATEDIFF(day, '19000101', [issued]) % 7) + 7) % 7", sql);   // Friday, Monday = 0
        var saturday = ExpressionCompiler.Compile("addWorkingDays(row.a, 3, 'saturday')", ["row"]).ToSql(_ => ("[a]", false), DateTime.Now).Sql;
        Assert.Contains("((5 - (DATEDIFF", saturday);
        var ex = Assert.Throws<ExpressionException>(() => ExpressionCompiler.Compile("addWorkingDays(row.a, 3, row.b)", ["row"]).ToSql(_ => ("[x]", false), DateTime.Now));
        Assert.Equal("not-translatable", ex.Code);
    }

    /// <summary>The formula of the SQL form worked out in C#: the same steps (full weeks of six working days, then the rest from the day off's position), against the old calculator.</summary>
    private static DateTime Formula(DateTime date, int count, int off)
    {
        var weekday = (int)(date.Date - new DateTime(1900, 1, 1)).TotalDays % 7;
        var gap = (off - weekday + 7) % 7;
        var next = gap == 0 ? 7 : gap;
        if (count == 0) return date;
        var rest = (count - 1) % 6 + 1;
        return date.AddDays(7 * ((count - 1) / 6) + (rest < next ? rest : rest + 1));
    }

    [Fact]
    public void The_database_form_of_add_working_days_gives_what_counting_day_by_day_gives()
    {
        static DateTime Counted(DateTime date, int days)
        {
            while (days > 0)
            {
                date = date.AddDays(1);
                if (date.DayOfWeek != DayOfWeek.Friday) days--;
            }
            return date;
        }

        for (var day = 0; day < 21; day++)
            for (var count = 0; count <= 40; count++)
            {
                var start = new DateTime(2026, 12, 1).AddDays(day);
                Assert.Equal(Counted(start, count), Formula(start, count, 4));
            }
    }

    [Fact]
    public void An_exists_may_carry_an_expression_over_the_member_row()
    {
        Assert.True(RecordFilter.IsWhere(J("""{ "exists": { "model": "wq.part", "match": { "owner": "id" }, "expr": "row['issued'] != null && addWorkingDays(row['issued'], 10) < now()" } }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "exists": { "model": "wq.part", "match": { "owner": "id" }, "expr": "matches(row.a, 'x')" } }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "exists": { "model": "wq.part", "match": { "owner": "id" }, "expr": "row.a ==" } }""")));
        Assert.True(RecordFilter.IsWhere(J("""{ "notExists": { "model": "wq.part", "match": { "owner": "id" } } }""")));
    }

    [Fact]
    public void A_child_pick_names_one_match_an_order_and_a_value()
    {
        Assert.Empty(RecordChildPick.Check(J("""{ "first": { "model": "wq.part", "match": { "owner": "id" }, "pick": "min", "order": "no", "field": "issued" } }""")));
        Assert.NotEmpty(RecordChildPick.Check(J("""{ "first": { "model": "wq.part", "match": { "owner": "id" }, "pick": "middle", "order": "no", "field": "issued" } }""")));
        Assert.NotEmpty(RecordChildPick.Check(J("""{ "first": { "model": "part", "match": { "owner": "id" }, "pick": "min", "order": "no", "field": "issued" } }""")));
        Assert.NotEmpty(RecordChildPick.Check(J("""{ "first": { "model": "wq.part", "match": { "a": "id", "b": "id" }, "pick": "min", "order": "no", "field": "issued" } }""")));
        Assert.Equal(["id"], RecordChildPick.OwnFields(RecordChildPick.Read("""{ "first": { "model": "wq.part", "match": { "owner": "id" }, "pick": "max", "order": "no", "field": "issued" } }""")));
    }

    [Fact]
    public void An_aggregate_checks_days_distinct_sort_and_limit()
    {
        var provider = new RecordAggregateProvider(null!);
        var ok = provider.ValidateParameters(J("""{ "recordType": "wq.item", "groupBy": "vendor", "with": { "first": { "model": "wq.part", "match": { "item": "id" }, "pick": "min", "order": "no", "field": "issued" } }, "measures": [ { "name": "delay", "fn": "avg", "days": { "from": "planned", "to": "first" } }, { "name": "vendors", "fn": "countDistinct", "field": "vendor" } ], "sort": [ "-delay", "vendor" ], "limit": 10 }"""));
        Assert.Empty(ok);
        Assert.Contains("/measures/0/days", provider.ValidateParameters(J("""{ "recordType": "wq.item", "measures": [ { "name": "d", "fn": "count", "days": { "from": "a", "to": "b" } } ] }""")).Select(e => e.Pointer));
        Assert.Contains("/limit", provider.ValidateParameters(J("""{ "recordType": "wq.item", "measures": [ { "name": "n", "fn": "count" } ], "limit": 0 }""")).Select(e => e.Pointer));
        Assert.Contains("/sort", provider.ValidateParameters(J("""{ "recordType": "wq.item", "measures": [ { "name": "n", "fn": "count" } ], "sort": "n" }""")).Select(e => e.Pointer));
    }

    [Fact]
    public void A_distinct_count_counts_each_value_once_and_leaves_the_empty_out()
    {
        var rows = new List<object?[]> { new object?[] { "a", 1 }, new object?[] { "a", 1 }, new object?[] { "b", 2 }, new object?[] { "c", null } };
        var totals = EntityAggregateProvider.Totals(rows, [new AggregateMeasure("n", "countDistinct", 1), new AggregateMeasure("all", "count", null)]);
        Assert.Equal(2, totals["n"]);
        Assert.Equal(4, totals["all"]);
    }

    [Fact]
    public void An_entity_write_step_may_name_the_permission_that_stands_for_the_entitys_own_right()
    {
        var action = new EntityUpdateAction(null!, EntityCatalog.Default());
        Assert.DoesNotContain(action.ValidateParameters(J("""{ "entity": "Vendor", "permission": "VDR.Edit", "map": { "code": "VendorCode" } }""")), e => e.Pointer == "/permission");
        Assert.Contains(action.ValidateParameters(J("""{ "entity": "Vendor", "permission": "edit it", "map": { "code": "VendorCode" } }""")), e => e.Pointer == "/permission");
        Assert.Contains(action.ValidateParameters(J("""{ "entity": "Vendor", "permission": 5, "map": { "code": "VendorCode" } }""")), e => e.Pointer == "/permission");
    }
}
