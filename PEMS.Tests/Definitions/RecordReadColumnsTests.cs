using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch A; P5): the read-time columns of a record grid: counts of child rows (one grouped read for the page), composed text columns, computed columns and the cap.
/// A source without them is checked as before.
/// </summary>
public sealed class RecordReadColumnsTests
{
    private const string Item = """
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "due-date", "type": "date", "title": { "fa": "موعد", "en": "Due" } },
            { "slug": "parent", "type": "lookup", "target": "wq.item", "title": { "fa": "والد", "en": "Parent" } },
            { "slug": "points", "type": "number", "title": { "fa": "امتیاز", "en": "Points" } },
            { "slug": "secret", "type": "text", "read": ["Boss"], "title": { "fa": "محرمانه", "en": "Secret" } },
            { "slug": "state", "type": "text", "title": { "fa": "وضعیت", "en": "State" } } ] }
        """;

    private static RecordType Type() => ModelRecords.Parse("wq", "item", Item);

    private static JsonObject Source(string more) => JsonNode.Parse($$"""
        { "recordType": "wq.item", "fields": ["title", "due-date", "state", "parent"], "lookups": [ { "name": "parentTitle", "field": "parent", "label": "title" } ] {{more}} }
        """)!.AsObject();

    private static IReadOnlyList<PEMS.Application.Definitions.DefinitionFieldError> Checked(string more) => new RecordGridProvider(null!).ValidateParameters(Source(more));

    private static IReadOnlyList<PEMS.Application.Definitions.DefinitionFieldError> Full() => Checked("""
            , "counts": [ { "name": "subtaskCount", "recordType": "wq.item", "parent": "parent", "where": { "is-active": true } },
                          { "name": "points", "recordType": "wq.item", "parent": "parent", "measure": "sum", "field": "points" },
                          { "name": "latestState", "recordType": "wq.item", "parent": "parent", "measure": "latest", "field": "state", "order": "due-date" } ],
              "labels": [ { "name": "heading", "template": "{title} ({subtaskCount})" }, { "name": "under", "template": "{parentTitle} / {heading}" } ],
              "computed": [ { "name": "isOverdue", "expression": "row['due-date'] != null && row['due-date'] < today() && row.state != 'Done' && row.subtaskCount == 0", "sortable": false },
                            { "name": "mine", "expression": "hasRole('Planner') || hasPermission('Tasks.Manage') || row.assignee == user.employee" } ],
              "limit": 20
            """);

    [Fact]
    public void A_source_with_every_read_time_input_validates_and_one_without_is_unchanged()
    {
        Assert.Empty(Checked(""));
        Assert.True(Full().Count == 0, string.Join(" | ", Full().Select(e => e.Pointer + ": " + e.Message)));
        Assert.Empty(Checked("""
            , "counts": [ { "name": "subtaskCount", "recordType": "wq.item", "parent": "parent", "where": { "is-active": true } },
                          { "name": "points", "recordType": "wq.item", "parent": "parent", "measure": "sum", "field": "points" },
                          { "name": "latestState", "recordType": "wq.item", "parent": "parent", "measure": "latest", "field": "state", "order": "due-date" } ],
              "labels": [ { "name": "heading", "template": "{title} ({subtaskCount})" }, { "name": "under", "template": "{parentTitle} / {heading}" } ],
              "computed": [ { "name": "isOverdue", "expression": "row['due-date'] != null && row['due-date'] < today() && row.state != 'Done' && row.subtaskCount == 0", "sortable": false },
                            { "name": "mine", "expression": "hasRole('Planner') || hasPermission('Tasks.Manage') || row.assignee == user.employee" } ],
              "limit": 20
            """));
        Assert.Equal(new[] { "subtaskCount", "heading", "isOverdue" }, RecordReadColumns.Added(Source("""
            , "counts": [ { "name": "subtaskCount", "recordType": "wq.item", "parent": "parent" } ], "labels": [ { "name": "heading", "template": "{title}" } ], "computed": [ { "name": "isOverdue", "expression": "true" } ]
            """)));
    }

    [Theory]
    [InlineData(""", "counts": [ { "name": "title", "recordType": "wq.item", "parent": "parent" } ]""", "/counts/0/name")]                       // clashes with a field
    [InlineData(""", "counts": [ { "name": "parentTitle", "recordType": "wq.item", "parent": "parent" } ]""", "/counts/0/name")]                 // clashes with a lookup column
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent" }, { "name": "n", "recordType": "wq.item", "parent": "parent" } ]""", "/counts/1/name")]
    [InlineData(""", "counts": [ { "name": "n", "parent": "parent" } ]""", "/counts/0/recordType")]
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item" } ]""", "/counts/0/parent")]
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "max" } ]""", "/counts/0/field")]       // a measure without its field
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent", "field": "points" } ]""", "/counts/0/field")]      // a count has none
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "avg", "field": "points" } ]""", "/counts/0/measure")]
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent", "order": "due-date" } ]""", "/counts/0/order")]    // only a latest has an order
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent", "where": { "$or": [ { "a": 1 } ] } } ]""", "/counts/0/where")]
    [InlineData(""", "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent", "group": "x" } ]""", "/counts/0/group")]
    [InlineData(""", "counts": [ ]""", "/counts")]
    [InlineData(""", "labels": [ { "name": "heading", "template": "no placeholder" } ]""", "/labels/0/template")]
    [InlineData(""", "labels": [ { "name": "heading", "template": "{nope}" } ]""", "/labels/0/template")]                                        // not a column of the rows
    [InlineData(""", "labels": [ { "name": "heading", "template": "{heading}" } ]""", "/labels/0/template")]                                     // not itself
    [InlineData(""", "computed": [ { "name": "c" } ]""", "/computed/0/expression")]
    [InlineData(""", "computed": [ { "name": "c", "expression": "values.title" } ]""", "/computed/0/expression")]                               // only row and user
    [InlineData(""", "computed": [ { "name": "c", "expression": "row.title +" } ]""", "/computed/0/expression")]
    [InlineData(""", "computed": [ { "name": "c", "expression": "row.points > 3", "sortable": true } ]""", "/computed/0/sortable")]
    [InlineData(""", "computed": [ { "name": "canMove", "gate": "transition", "expression": "1 == 1" } ]""", "/computed/0/gate")]               // a gate column (P19) has no expression
    [InlineData(""", "limit": 0""", "/limit")]
    [InlineData(""", "limit": 5001""", "/limit")]
    [InlineData(""", "limit": "20" """, "/limit")]
    [InlineData(""", "sort": ["-n"], "limit": 20, "counts": [ { "name": "n", "recordType": "wq.item", "parent": "parent" } ]""", "/sort")]       // a source with a limit does not sort by an added column
    public void A_wrong_read_time_input_is_refused_where_it_stands(string more, string pointer) => Assert.Contains(Checked(more), e => e.Pointer == pointer);

    [Fact]
    public void The_start_check_names_a_count_whose_child_does_not_fit()
    {
        var types = new Dictionary<string, RecordType> { ["wq.item"] = Type() };
        string[] Problems(string counts) => RecordSchemaApplier.Usage("data-source x", Source(", \"counts\": " + counts), types).ToArray();
        Assert.Empty(Problems("""[ { "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "latest", "field": "state", "order": "due-date", "where": { "state": "Open" } } ]"""));
        Assert.Contains(Problems("""[ { "name": "n", "recordType": "wq.nope", "parent": "parent" } ]"""), p => p.Contains("the count 'n': the record type 'wq.nope' does not exist", StringComparison.Ordinal));
        Assert.Contains(Problems("""[ { "name": "n", "recordType": "wq.item", "parent": "points" } ]"""), p => p.Contains("'points' is not a lookup of wq.item to wq.item", StringComparison.Ordinal));
        Assert.Contains(Problems("""[ { "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "sum", "field": "title" } ]"""), p => p.Contains("'title' is not a number or decimal field", StringComparison.Ordinal));
        Assert.Contains(Problems("""[ { "name": "n", "recordType": "wq.item", "parent": "parent", "where": { "nope": 1 } } ]"""), p => p.Contains("'nope' of where is not a field of wq.item", StringComparison.Ordinal));
    }

    [Fact]
    public void A_count_is_one_grouped_read_for_the_ids_of_the_page_under_the_childs_where()
    {
        var p = new List<object?>();
        var sql = RecordReadColumns.CountSql(Type(), JsonNode.Parse("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "where": { "state": "Open" } }""")!.AsObject(), [3, 5, 8], [], "sara", p);
        Assert.Equal("SELECT [parent] AS [k], COUNT(*) AS [v] FROM [wq].[item] WHERE [state] = @p0 AND [parent] IN (@p1, @p2, @p3) GROUP BY [parent];", sql);
        Assert.Equal(new object?[] { "Open", 3, 5, 8 }, p);

        p = [];
        Assert.Equal("SELECT [parent] AS [k], COALESCE(SUM([points]), 0) AS [v] FROM [wq].[item] WHERE [parent] IN (@p0) GROUP BY [parent];",
            RecordReadColumns.CountSql(Type(), JsonNode.Parse("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "sum", "field": "points" }""")!.AsObject(), [3], [], null, p));
        p = [];
        Assert.Equal("SELECT [parent] AS [k], MAX([points]) AS [v] FROM [wq].[item] WHERE [parent] IN (@p0) GROUP BY [parent];",
            RecordReadColumns.CountSql(Type(), JsonNode.Parse("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "max", "field": "points" }""")!.AsObject(), [3], [], null, p));
        // latest: the field of the newest child row by order, then by id, one row per parent
        p = [];
        Assert.Equal("SELECT x.[k], x.[v] FROM (SELECT [parent] AS [k], [state] AS [v], ROW_NUMBER() OVER (PARTITION BY [parent] ORDER BY [due-date] DESC, [id] DESC) AS [n] FROM [wq].[item] WHERE [parent] IN (@p0, @p1)) x WHERE x.[n] = 1;",
            RecordReadColumns.CountSql(Type(), JsonNode.Parse("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "latest", "field": "state", "order": "due-date" }""")!.AsObject(), [3, 5], [], null, p));
    }

    private static List<Dictionary<string, object?>> Rows() =>
    [
        new() { ["id"] = 3, ["title"] = "Pump", ["due-date"] = "2026-12-01T00:00:00", ["state"] = "Open", ["secret"] = null, ["parentTitle"] = "Plant" },
        new() { ["id"] = 5, ["title"] = "Valve", ["due-date"] = null, ["state"] = "Done", ["secret"] = null, ["parentTitle"] = null },
    ];

    [Fact]
    public void A_parent_without_child_rows_counts_zero_and_a_child_the_reader_may_not_read_gives_nothing()
    {
        var rows = Rows();
        RecordReadColumns.FillCount(rows, "n", "count", new Dictionary<int, object?> { [3] = 4 });
        Assert.Equal(new object?[] { 4, 0 }, rows.Select(r => r["n"]));
        RecordReadColumns.FillCount(rows, "total", "sum", new Dictionary<int, object?> { [5] = 7 });
        Assert.Equal(new object?[] { 0, 7 }, rows.Select(r => r["total"]));
        RecordReadColumns.FillCount(rows, "latest", "latest", new Dictionary<int, object?> { [3] = "A" });
        Assert.Equal(new object?[] { "A", null }, rows.Select(r => r["latest"]));
        // no read right of the child
        RecordReadColumns.FillCount(rows, "n", "count", null);
        Assert.Equal(new object?[] { 0, 0 }, rows.Select(r => r["n"]));
        RecordReadColumns.FillCount(rows, "latest", "max", null);
        Assert.Equal(new object?[] { null, null }, rows.Select(r => r["latest"]));
    }

    [Fact]
    public void Labels_and_computed_columns_read_the_columns_before_them_and_a_hidden_field_reads_empty()
    {
        var rows = Rows();
        RecordReadColumns.FillCount(rows, "n", "count", new Dictionary<int, object?> { [3] = 2 });
        RecordReadColumns.FillLabels(rows, JsonNode.Parse("""[ { "name": "heading", "template": "{parentTitle} / {title} ({n})" }, { "name": "note", "template": "{secret}" } ]""")!.AsArray());
        Assert.Equal(new object?[] { "Plant / Pump (2)", "Valve (0)" }, rows.Select(r => r["heading"]));
        Assert.All(rows, r => Assert.Null(r["note"]));   // the secret field was read empty for this reader, so the template has nothing to show

        var user = new Dictionary<string, object?> { ["name"] = "sara", ["roles"] = new List<string> { "Planner" }, ["employee"] = 7 };
        RecordReadColumns.FillComputed(rows, JsonNode.Parse("""
            [ { "name": "isOverdue", "expression": "row['due-date'] != null && row['due-date'] < today() && row.state != 'Done'" },
              { "name": "busy", "expression": "row.n > 1 && row.isOverdue" },
              { "name": "double", "expression": "row.n * 2.5" },
              { "name": "may", "expression": "hasPermission('Tasks.Manage') && hasRole('Planner') && user.employee == 7" },
              { "name": "leak", "expression": "coalesce(row.secret, 'nothing')" },
              { "name": "broken", "expression": "row.title * 2" } ]
            """)!.AsArray(), user, ["Tasks.Manage"], new DateTime(2026, 12, 18, 9, 0, 0));
        Assert.Equal(new object?[] { true, false }, rows.Select(r => r["isOverdue"]));
        Assert.Equal(new object?[] { true, false }, rows.Select(r => r["busy"]));       // over a count and an earlier computed column
        Assert.Equal(new object?[] { 5L, 0L }, rows.Select(r => r["double"]));
        Assert.All(rows, r => Assert.Equal(true, r["may"]));
        Assert.All(rows, r => Assert.Equal("nothing", r["leak"]));
        Assert.All(rows, r => Assert.Null(r["broken"]));                                 // an expression that fails leaves the cell empty

        rows = Rows();
        RecordReadColumns.FillComputed(rows, JsonNode.Parse("""[ { "name": "may", "expression": "hasPermission('Tasks.Manage')" } ]""")!.AsArray(), user, [], DateTime.Today);
        Assert.All(rows, r => Assert.Equal(false, r["may"]));
    }

    [Fact]
    public void The_cap_takes_the_first_rows_under_the_fixed_conditions_and_the_user_filters_within_them()
    {
        Assert.Equal(20, RecordReadColumns.Limit("20"));
        Assert.Null(RecordReadColumns.Limit(null));
        Assert.Null(RecordReadColumns.Limit("0"));
        Assert.Null(RecordReadColumns.Limit("5001"));
        Assert.Equal(" FROM (SELECT TOP (20) * FROM [wq].[item] WHERE [state] = @p0 ORDER BY [due-date] DESC, [id] ASC) AS [capped] WHERE [title] LIKE @p1",
            RecordReadColumns.CappedFrom(Type(), 20, " WHERE [state] = @p0", "[due-date] DESC, [id] ASC", " WHERE [title] LIKE @p1"));
    }
}
