using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-35 (ADR-0017): rollup fields, totals of child records kept on the parent: the definition check, the start check and the statement that works the total out.</summary>
public sealed class RecordRollupTests
{
    private static string Audit(string fields) => $$"""
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } }{{fields}} ] }
        """;

    private const string Rollups = """
        ,
        { "slug": "item-count", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "count", "where": { "is-active": true } }, "title": { "fa": "تعداد ردیف", "en": "Lines" } },
        { "slug": "total", "type": "decimal", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "sum", "field": "amount" }, "title": { "fa": "جمع", "en": "Total" } },
        { "slug": "average", "type": "decimal", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "avg", "field": "amount" }, "title": { "fa": "میانگین", "en": "Average" } }
        """;

    private const string Item = """
        { "fields": [
            { "slug": "audit-id", "type": "lookup", "target": "audit.audit", "title": { "fa": "ممیزی", "en": "Audit" } },
            { "slug": "amount", "type": "decimal", "title": { "fa": "مبلغ", "en": "Amount" } },
            { "slug": "note", "type": "text", "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string fields) => new ModelDefinitionKind().Validate(Audit(fields), new DefinitionLimits());

    private static Dictionary<string, RecordType> Types(string item = Item)
    {
        var audit = ModelRecords.Parse("audit", "audit", Audit(Rollups));
        var child = ModelRecords.Parse("audit", "item", item);
        return new Dictionary<string, RecordType>(StringComparer.Ordinal) { [audit.Key] = audit, [child.Key] = child };
    }

    [Fact]
    public void A_number_or_decimal_field_may_keep_a_total_of_child_records()
    {
        Assert.Empty(Validate(Rollups));
        var audit = ModelRecords.Parse("audit", "audit", Audit(Rollups));
        var count = audit.Field("item-count")!.Rollup!;
        Assert.Equal(("audit.item", "audit-id", "count", (string?)null), (count.RecordType, count.Parent, count.Measure, count.Field));
        Assert.True(count.Where!["is-active"]!.GetValue<bool>());
        Assert.Equal("amount", audit.Field("total")!.Rollup!.Field);
        Assert.Null(audit.Field("title")!.Rollup);
        Assert.Empty(RecordRollups.Problems(audit, Types()));
    }

    [Theory]
    [InlineData("""{ "slug": "n", "type": "text", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "parent": "audit-id", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/recordType")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/parent")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "median", "field": "amount" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/measure")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "sum" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/field")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "count", "field": "amount" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/field")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "count", "where": [] }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/where")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "count", "sql": "x" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/sql")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "latest" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/field")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "max", "field": "amount", "order": "note" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/order")]
    [InlineData("""{ "slug": "n", "type": "number", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "latest", "field": "amount", "order": "x;y" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/order")]
    [InlineData("""{ "slug": "n", "type": "number", "required": true, "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup")]
    [InlineData("""{ "slug": "n", "type": "number", "formula": "1", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup")]
    public void A_bad_rollup_is_refused_at_its_pointer(string field, string pointer)
        => Assert.Contains(Validate("," + field), e => e.Pointer == pointer);

    [Fact]
    public void The_start_check_names_a_missing_child_a_parent_that_is_not_a_lookup_back_and_a_field_that_is_not_a_number()
    {
        var types = Types();
        var audit = types["audit.audit"];
        Assert.Contains(RecordRollups.Problems(audit, new Dictionary<string, RecordType> { ["audit.audit"] = audit }), p => p.Contains("'audit.item' does not exist", StringComparison.Ordinal));
        var wrongTarget = Types(Item.Replace("\"target\": \"audit.audit\"", "\"target\": \"audit.other\"", StringComparison.Ordinal));
        Assert.Contains(RecordRollups.Problems(audit, wrongTarget), p => p.Contains("'audit-id' is not a lookup", StringComparison.Ordinal));
        var textAmount = Types(Item.Replace("\"slug\": \"amount\", \"type\": \"decimal\"", "\"slug\": \"amount\", \"type\": \"text\"", StringComparison.Ordinal));
        Assert.Contains(RecordRollups.Problems(audit, textAmount), p => p.Contains("'amount' is not a number", StringComparison.Ordinal));
    }

    [Fact]
    public void The_total_is_worked_out_again_from_the_child_rows_of_the_parents_given()
    {
        var types = Types();
        var audit = types["audit.audit"];
        var parameters = new List<object?>();
        var sql = RecordRollups.RefreshSql(audit, audit.Field("item-count")!, types["audit.item"], parameters, [7, 9], null);
        Assert.Equal("UPDATE p SET p.[item-count] = (SELECT COUNT(*) FROM [rec].[audit_item] c WHERE [is-active] = @p0 AND c.[audit-id] = p.[id]) FROM [rec].[audit.audit] p WHERE p.[id] IN (@p1, @p2);",
            sql.Replace(RecordSql.Quoted("audit.item"), "[rec].[audit_item]", StringComparison.Ordinal).Replace(RecordSql.Quoted("audit.audit"), "[rec].[audit.audit]", StringComparison.Ordinal));
        Assert.Equal(new object?[] { true, 7, 9 }, parameters);

        var all = new List<object?>();
        var sum = RecordRollups.RefreshSql(audit, audit.Field("total")!, types["audit.item"], all, null, null);
        Assert.Contains("COALESCE(SUM(c.[amount]), 0)", sum, StringComparison.Ordinal);
        Assert.DoesNotContain("IN (", sum, StringComparison.Ordinal);
        Assert.Contains("AVG(CAST(c.[amount] AS decimal(38, 6)))", RecordRollups.RefreshSql(audit, audit.Field("average")!, types["audit.item"], [], null, null), StringComparison.Ordinal);
    }

    private const string Latest = """
        ,
        { "slug": "last-amount", "type": "decimal", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "latest", "field": "amount", "order": "note", "where": { "is-active": true } }, "title": { "fa": "آخرین مبلغ", "en": "Last amount" } },
        { "slug": "newest-amount", "type": "decimal", "rollup": { "recordType": "audit.item", "parent": "audit-id", "measure": "latest", "field": "amount" }, "title": { "fa": "جدیدترین مبلغ", "en": "Newest amount" } }
        """;

    [Fact]
    public void A_latest_keeps_the_field_of_the_newest_child_row_by_order_then_by_id()   // SCRUM-1206
    {
        Assert.Empty(Validate(Latest));
        var audit = ModelRecords.Parse("audit", "audit", Audit(Latest));
        var latest = audit.Field("last-amount")!.Rollup!;
        Assert.Equal(("latest", (string?)"amount", (string?)"note"), (latest.Measure, latest.Field, latest.Order));
        Assert.Null(audit.Field("newest-amount")!.Rollup!.Order);
        var child = ModelRecords.Parse("audit", "item", Item);
        var types = new Dictionary<string, RecordType>(StringComparer.Ordinal) { [audit.Key] = audit, [child.Key] = child };
        Assert.Empty(RecordRollups.Problems(audit, types));

        var parameters = new List<object?>();
        var sql = RecordRollups.RefreshSql(audit, audit.Field("last-amount")!, child, parameters, [4], null);
        Assert.Contains("(SELECT TOP (1) c.[amount] FROM", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY c.[note] DESC, c.[id] DESC)", sql, StringComparison.Ordinal);
        Assert.Contains("c.[audit-id] = p.[id]", sql, StringComparison.Ordinal);
        Assert.Equal(new object?[] { true, 4 }, parameters);
        Assert.Contains("ORDER BY c.[id] DESC)", RecordRollups.RefreshSql(audit, audit.Field("newest-amount")!, child, [], null, null), StringComparison.Ordinal);

        var badOrder = ModelRecords.Parse("audit", "audit", Audit(Latest.Replace("\"order\": \"note\"", "\"order\": \"missing\"", StringComparison.Ordinal)));
        Assert.Contains(RecordRollups.Problems(badOrder, new Dictionary<string, RecordType>(StringComparer.Ordinal) { [badOrder.Key] = badOrder, [child.Key] = child }),
            p => p.Contains("'missing' of order is not a field", StringComparison.Ordinal));
    }

    [Fact]
    public void The_parents_are_the_ones_the_child_pointed_to_before_and_after_the_write()
    {
        var before = new Dictionary<string, object?> { ["audit-id"] = 3 };
        var after = new Dictionary<string, object?> { ["audit-id"] = 5 };
        var empty = new Dictionary<string, object?> { ["audit-id"] = null };
        Assert.Equal(new[] { 3, 5 }, RecordRollups.Parents([before, after, empty, before], "audit-id"));
    }
}
