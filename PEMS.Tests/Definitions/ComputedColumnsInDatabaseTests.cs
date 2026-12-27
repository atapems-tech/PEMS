using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1384: a list is filtered and ordered by a worked-out column in the database, whatever its size; a column without a SQL form keeps the read in memory.</summary>
public sealed class ComputedColumnsInDatabaseTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 30, 0);

    private static (string Sql, SqlKind Kind) Sql(string expression, params string[] roles)
        => ExpressionCompiler.Compile(expression, ["row", "user"]).ToSqlValue(n => n switch
        {
            "title" or "status" or "due" => ("[" + n + "]", SqlKind.Text), "count" => ("[count]", SqlKind.Whole), "hours" => ("[hours]", SqlKind.Number), "open" => ("[open]", SqlKind.YesNo), "secret" => ("NULL", SqlKind.Nothing), _ => null,
        }, new ExpressionContext(new Dictionary<string, object?> { ["user"] = new Dictionary<string, object?> { ["roles"] = roles.ToList() } }, Now));

    [Fact]
    public void An_expression_is_the_value_Evaluate_gives()
    {
        Assert.Equal(("(CASE WHEN [open] = 1 THEN N'Yes' ELSE N'' END)", SqlKind.Text), Sql("row.open ? 'Yes' : ''"));
        Assert.Equal(("COALESCE([status], N'Draft')", SqlKind.Text), Sql("coalesce(row.status, 'Draft')"));
        Assert.Equal(("(CASE WHEN (CASE WHEN [status] = N'O''K' COLLATE Latin1_General_BIN2 THEN 1 ELSE 0 END) = 1 THEN 1 ELSE 0 END)", SqlKind.YesNo), Sql("row.status == 'O\\'K'"));
        Assert.Equal(("(CASE WHEN [due] < N'2026-12-24T09:30:00' COLLATE Latin1_General_BIN2 THEN 1 ELSE 0 END)", SqlKind.YesNo), Sql("row.due < now()"));
        Assert.Equal(("([hours] * [count])", SqlKind.Number), Sql("row.hours * row.count"));
        // what does not read the row is a constant: a right of the reader, the day
        Assert.Equal(("(CASE WHEN 1 = 1 THEN [title] ELSE N'' END)", SqlKind.Text), Sql("hasRole('Admin') ? row.title : ''", "Admin"));
        // a field hidden from the reader is nothing, whatever is made of it
        Assert.Equal(("(CASE WHEN 1 = 1 THEN 1 ELSE 0 END)", SqlKind.YesNo), Sql("row.secret == null"));
        Assert.Equal(SqlKind.Nothing, Sql("row.secret + 'x'").Kind);
    }

    [Theory]
    [InlineData("matches(row.title, 'x')")]
    [InlineData("row.title + row.count")]          // a text and a number: an error in Evaluate too
    [InlineData("row.open ? row.title : 1")]
    [InlineData("text(row.hours)")]
    [InlineData("row.unknown")]
    public void A_part_without_a_database_value_is_refused(string expression)
        => Assert.Equal("not-translatable", Assert.Throws<ExpressionException>(() => Sql(expression)).Code);

    private static RecordComputedSql Columns(string computed, string? labels = null) => new(new Dictionary<string, string?> { ["computed"] = computed, ["labels"] = labels }, "en",
        name => Task.FromResult<(string, SqlKind)?>(name is "status" or "title" ? ("[" + name + "]", SqlKind.Text) : null), _ => Task.FromResult(new ExpressionContext(new Dictionary<string, object?>(), Now)));

    [Fact]
    public async Task A_column_reads_the_columns_before_it_and_compares_the_text_it_shows()
    {
        var columns = Columns("""
            [ { "name": "status", "expression": "coalesce(row.status, 'New')", "texts": { "New": { "en": "Just made", "fa": "تازه" } } },
              { "name": "line", "expression": "row.status + '!'" }, { "name": "may", "gate": "edit" } ]
            """, """[ { "name": "full", "template": "{title} ({status})" } ]""");
        var shown = "(CASE WHEN COALESCE([status], N'New') = N'New' COLLATE Latin1_General_BIN2 THEN N'Just made' ELSE COALESCE([status], N'New') END)";
        Assert.Equal(shown, (await columns.OfAsync("Status"))!.Sql);
        Assert.Equal($"({shown} + N'!')", (await columns.OfAsync("line"))!.Sql);
        Assert.Contains("[title]", (await columns.OfAsync("full"))!.Sql, StringComparison.Ordinal);
        Assert.Null(await columns.OfAsync("may"));      // a gate is asked for the rows read
        Assert.Null(await columns.OfAsync("title"));    // a field is no added column
    }

    [Fact]
    public async Task A_text_names_a_column_of_its_row_and_is_worked_out_for_the_rows_read()
    {
        const string late = """[ { "name": "note", "expression": "row.status", "texts": { "Late": { "en": "{days} days late, {nothing}", "fa": "{days} روز دیر" } } } ]""";
        var rows = new List<Dictionary<string, object?>> { new() { ["status"] = "Late", ["days"] = 3 }, new() { ["status"] = "{days}", ["days"] = 1 } };
        RecordReadColumns.FillComputed(rows, (JsonArray)JsonNode.Parse(late)!, new Dictionary<string, object?>(), [], Now, "en");
        Assert.Equal(["3 days late, {nothing}", "{days}"], rows.Select(r => r["note"]));
        Assert.Null(await Columns(late).OfAsync("note"));      // no database value: sorted and filtered over the rows read
    }

    [Theory]
    [InlineData("eng-docs-list", new[] { "statusText", "delayDays", "frozenText" })]
    [InlineData("document-register-list", new[] { "statusText", "delayDays", "disciplineText" })]
    public async Task The_status_the_delay_and_the_discipline_of_the_document_lists_are_compared_in_the_database(string source, string[] names)
    {
        var parameters = ShippedDefinitions.Load("data-source", source)["payload"]!["parameters"]!;
        var columns = new RecordComputedSql(new Dictionary<string, string?> { ["computed"] = parameters["computed"]!.ToJsonString() }, "fa", name => Task.FromResult<(string, SqlKind)?>(name switch
        {
            "planned-date" or "actual-date" => RecordComputedSql.Field(new RecordField(name, "date", null, false, 18, 2, false, false, null, null, null, null, null, null), "[" + name + "]"),
            "frozen" => ("[frozen]", SqlKind.YesNo), "status" or "disciplineName" => ("[" + name + "]", SqlKind.Text), _ => null,
        }), _ => Task.FromResult(new ExpressionContext(new Dictionary<string, object?>(), Now)));
        foreach (var name in names) Assert.NotNull(await columns.OfAsync(name));
        Assert.Equal("decimal", (await columns.OfAsync("delayDays"))!.Field.Type);
    }
}
