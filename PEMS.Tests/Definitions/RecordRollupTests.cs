using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-35 (ADR-0017): rollup fields, totals of child records kept on the parent: the definition check, the start check and the statement that works the total out.</summary>
public sealed class RecordRollupTests
{
    private static string Audit(string fields) => $$"""
        { "titleField": "title",
          "fields": [
            { "name": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } }{{fields}} ] }
        """;

    private const string Rollups = """
        ,
        { "name": "itemCount", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count", "where": { "isActive": true } }, "title": { "fa": "تعداد ردیف", "en": "Lines" } },
        { "name": "total", "type": "decimal", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "sum", "field": "amount" }, "title": { "fa": "جمع", "en": "Total" } },
        { "name": "average", "type": "decimal", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "avg", "field": "amount" }, "title": { "fa": "میانگین", "en": "Average" } }
        """;

    private const string Item = """
        { "fields": [
            { "name": "auditId", "type": "lookup", "target": "audit", "title": { "fa": "ممیزی", "en": "Audit" } },
            { "name": "amount", "type": "decimal", "title": { "fa": "مبلغ", "en": "Amount" } },
            { "name": "note", "type": "text", "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string fields) => new RecordTypeKind().Validate(Audit(fields), new DefinitionLimits());

    private static Dictionary<string, RecordType> Types(string item = Item)
    {
        var audit = RecordTypeKind.Parse("audit", Audit(Rollups));
        var child = RecordTypeKind.Parse("audit-item", item);
        return new Dictionary<string, RecordType>(StringComparer.Ordinal) { [audit.Key] = audit, [child.Key] = child };
    }

    [Fact]
    public void A_number_or_decimal_field_may_keep_a_total_of_child_records()
    {
        Assert.Empty(Validate(Rollups));
        var audit = RecordTypeKind.Parse("audit", Audit(Rollups));
        var count = audit.Field("itemCount")!.Rollup!;
        Assert.Equal(("audit-item", "auditId", "count", (string?)null), (count.RecordType, count.Parent, count.Measure, count.Field));
        Assert.True(count.Where!["isActive"]!.GetValue<bool>());
        Assert.Equal("amount", audit.Field("total")!.Rollup!.Field);
        Assert.Null(audit.Field("title")!.Rollup);
        Assert.Empty(RecordRollups.Problems(audit, Types()));
    }

    [Theory]
    [InlineData("""{ "name": "n", "type": "text", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "parent": "auditId", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/recordType")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/parent")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "median", "field": "amount" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/measure")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "sum" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/field")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count", "field": "amount" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/field")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count", "where": [] }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/where")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count", "sql": "x" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/sql")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "latest" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/field")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "max", "field": "amount", "order": "note" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/order")]
    [InlineData("""{ "name": "n", "type": "number", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "latest", "field": "amount", "order": "x;y" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup/order")]
    [InlineData("""{ "name": "n", "type": "number", "required": true, "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup")]
    [InlineData("""{ "name": "n", "type": "number", "compute": "1", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count" }, "title": { "fa": "ن", "en": "N" } }""", "/fields/1/rollup")]
    public void A_bad_rollup_is_refused_at_its_pointer(string field, string pointer)
        => Assert.Contains(Validate("," + field), e => e.Pointer == pointer);

    [Fact]
    public void The_start_check_names_a_missing_child_a_parent_that_is_not_a_lookup_back_and_a_field_that_is_not_a_number()
    {
        var types = Types();
        var audit = types["audit"];
        Assert.Contains(RecordRollups.Problems(audit, new Dictionary<string, RecordType> { ["audit"] = audit }), p => p.Contains("'audit-item' does not exist", StringComparison.Ordinal));
        var wrongTarget = Types(Item.Replace("\"target\": \"audit\"", "\"target\": \"other\"", StringComparison.Ordinal));
        Assert.Contains(RecordRollups.Problems(audit, wrongTarget), p => p.Contains("'auditId' is not a lookup", StringComparison.Ordinal));
        var textAmount = Types(Item.Replace("\"name\": \"amount\", \"type\": \"decimal\"", "\"name\": \"amount\", \"type\": \"text\"", StringComparison.Ordinal));
        Assert.Contains(RecordRollups.Problems(audit, textAmount), p => p.Contains("'amount' is not a number", StringComparison.Ordinal));
    }

    [Fact]
    public void The_total_is_worked_out_again_from_the_child_rows_of_the_parents_given()
    {
        var types = Types();
        var audit = types["audit"];
        var parameters = new List<object?>();
        var sql = RecordRollups.RefreshSql(audit, audit.Field("itemCount")!, types["audit-item"], parameters, [7, 9], null);
        Assert.Equal("UPDATE p SET p.[itemCount] = (SELECT COUNT(*) FROM [rec].[audit_item] c WHERE [IsActive] = @p0 AND c.[auditId] = p.[Id]) FROM [rec].[audit] p WHERE p.[Id] IN (@p1, @p2);",
            sql.Replace(RecordSql.Quoted("audit-item"), "[rec].[audit_item]", StringComparison.Ordinal).Replace(RecordSql.Quoted("audit"), "[rec].[audit]", StringComparison.Ordinal));
        Assert.Equal(new object?[] { true, 7, 9 }, parameters);

        var all = new List<object?>();
        var sum = RecordRollups.RefreshSql(audit, audit.Field("total")!, types["audit-item"], all, null, null);
        Assert.Contains("COALESCE(SUM(c.[amount]), 0)", sum, StringComparison.Ordinal);
        Assert.DoesNotContain("IN (", sum, StringComparison.Ordinal);
        Assert.Contains("AVG(CAST(c.[amount] AS decimal(38, 6)))", RecordRollups.RefreshSql(audit, audit.Field("average")!, types["audit-item"], [], null, null), StringComparison.Ordinal);
    }

    private const string Latest = """
        ,
        { "name": "lastAmount", "type": "decimal", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "latest", "field": "amount", "order": "note", "where": { "isActive": true } }, "title": { "fa": "آخرین مبلغ", "en": "Last amount" } },
        { "name": "newestAmount", "type": "decimal", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "latest", "field": "amount" }, "title": { "fa": "جدیدترین مبلغ", "en": "Newest amount" } }
        """;

    [Fact]
    public void A_latest_keeps_the_field_of_the_newest_child_row_by_order_then_by_id()   // SCRUM-1206
    {
        Assert.Empty(Validate(Latest));
        var audit = RecordTypeKind.Parse("audit", Audit(Latest));
        var latest = audit.Field("lastAmount")!.Rollup!;
        Assert.Equal(("latest", (string?)"amount", (string?)"note"), (latest.Measure, latest.Field, latest.Order));
        Assert.Null(audit.Field("newestAmount")!.Rollup!.Order);
        var child = RecordTypeKind.Parse("audit-item", Item);
        var types = new Dictionary<string, RecordType>(StringComparer.Ordinal) { [audit.Key] = audit, [child.Key] = child };
        Assert.Empty(RecordRollups.Problems(audit, types));

        var parameters = new List<object?>();
        var sql = RecordRollups.RefreshSql(audit, audit.Field("lastAmount")!, child, parameters, [4], null);
        Assert.Contains("(SELECT TOP (1) c.[amount] FROM", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY c.[note] DESC, c.[Id] DESC)", sql, StringComparison.Ordinal);
        Assert.Contains("c.[auditId] = p.[Id]", sql, StringComparison.Ordinal);
        Assert.Equal(new object?[] { true, 4 }, parameters);
        Assert.Contains("ORDER BY c.[Id] DESC)", RecordRollups.RefreshSql(audit, audit.Field("newestAmount")!, child, [], null, null), StringComparison.Ordinal);

        var badOrder = RecordTypeKind.Parse("audit", Audit(Latest.Replace("\"order\": \"note\"", "\"order\": \"missing\"", StringComparison.Ordinal)));
        Assert.Contains(RecordRollups.Problems(badOrder, new Dictionary<string, RecordType>(StringComparer.Ordinal) { [badOrder.Key] = badOrder, [child.Key] = child }),
            p => p.Contains("'missing' of order is not a field", StringComparison.Ordinal));
    }

    [Fact]
    public void The_parents_are_the_ones_the_child_pointed_to_before_and_after_the_write()
    {
        var before = new Dictionary<string, object?> { ["auditId"] = 3 };
        var after = new Dictionary<string, object?> { ["auditId"] = 5 };
        var empty = new Dictionary<string, object?> { ["auditId"] = null };
        Assert.Equal(new[] { 3, 5 }, RecordRollups.Parents([before, after, empty, before], "auditId"));
    }
}
