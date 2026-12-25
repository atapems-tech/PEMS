using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1252 (design §3.4c, §3.4d "Transition"): the four kinds in [admin].[module|model|screen|workflow]: the key of a row, what the store serves from it, and the write batch.</summary>
public sealed class AdminDefinitionTablesTests
{
    private static AdminDefinitionTables.Published Item(string kind, string key, string payload = "{}", params DefinitionRef[] refs)
        => new(kind, key, 3, payload, DefinitionService.Hash(payload), """{"fa":"الف","en":"A"}""", true, false, "Shipped", new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc), "system", refs);

    [Theory]
    [InlineData("module", "survey", null, "survey", "survey")]
    [InlineData("model", "survey", null, "question", "survey.question")]
    [InlineData("screen", "survey", "question", "board", "survey.question.board")]
    [InlineData("screen", "survey", null, "dashboard", "survey.dashboard")]
    [InlineData("workflow", "survey", "question", "question-flow", "survey.question")]
    public void A_row_is_served_under_its_slug_address(string kind, string module, string? model, string slug, string key)
    {
        var row = new AdminDefinitionRow(kind, module, model, slug, """{"a":1}""", 4, null, DateTime.UtcNow);
        Assert.Equal(key, row.Key);
        var published = row.ToPublished();
        Assert.Equal((kind, key, "core", 4), (published.Kind, published.Key, published.AppKey, published.VersionNumber));
        Assert.Equal(DefinitionService.Hash("""{"a":1}"""), published.ContentHash);   // the same hash as the old tables give
    }

    [Fact]
    public void Only_the_four_kinds_are_kept_in_admin()
    {
        foreach (var kind in new[] { "module", "model", "screen", "workflow" }) Assert.True(AdminDefinitionTables.Holds(kind), kind);
        foreach (var kind in new[] { "record-type", "page", "form", "data-source" }) Assert.False(AdminDefinitionTables.Holds(kind), kind);
        Assert.Equal("[admin].[workflow]", AdminDefinitionTables.Table("workflow"));
    }

    [Fact]
    public void A_model_is_written_to_its_row_its_version_and_its_references_in_one_transaction()
    {
        var command = AdminDefinitionTables.WriteCommand(Item("model", "survey.question", """{"fields":[],"workflow":"question-flow"}""", new DefinitionRef("model", "survey.survey", "lookup")));
        Assert.NotNull(command);
        var (sql, parameters) = command.Value;
        Assert.Equal(new object?[] { "survey", null, "question" }, parameters.Take(3).ToArray());
        Assert.StartsWith("BEGIN TRY BEGIN TRANSACTION; UPDATE [admin].[model] SET [title] = ", sql, StringComparison.Ordinal);
        Assert.Contains("WHERE [module] = @p0 AND [slug] = @p2;", sql, StringComparison.Ordinal);
        Assert.Contains("IF @@ROWCOUNT = 0 INSERT INTO [admin].[model] ([module], [slug], [title], [origin], [is-customized], [payload], [version], [workflow], [created-by])", sql, StringComparison.Ordinal);
        Assert.Contains("INSERT INTO [admin].[definition-version]", sql, StringComparison.Ordinal);
        Assert.Contains("SET [status] = N'retired'", sql, StringComparison.Ordinal);
        Assert.Contains("INSERT INTO [admin].[definition-reference]", sql, StringComparison.Ordinal);
        Assert.EndsWith("ROLLBACK TRANSACTION; THROW; END CATCH;", sql, StringComparison.Ordinal);
        Assert.Contains("question-flow", parameters);
        Assert.Contains("survey.survey", parameters);
        Assert.Contains("system", parameters);
        Assert.DoesNotContain("survey.question", sql, StringComparison.Ordinal);   // values are parameters, never in the SQL
    }

    [Fact]
    public void A_module_writes_its_switch_order_and_licence_columns()
    {
        var (sql, parameters) = AdminDefinitionTables.WriteCommand(Item("module", "survey", """{"enabled":false,"order":2,"license":"survey"}"""))!.Value;
        Assert.Contains("UPDATE [admin].[module] SET", sql, StringComparison.Ordinal);
        Assert.Contains("[order] = ", sql, StringComparison.Ordinal);
        Assert.Contains("[is-enabled] = ", sql, StringComparison.Ordinal);
        Assert.Contains(2, parameters);
        Assert.Contains(false, parameters);
        Assert.Contains("[license] = ", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void A_module_screen_has_no_model_and_a_workflow_takes_its_slug_from_the_payload()
    {
        var (screenSql, screenParameters) = AdminDefinitionTables.WriteCommand(Item("screen", "survey.dashboard", """{"purpose":"dashboard"}"""))!.Value;
        Assert.Null(screenParameters[1]);
        Assert.Contains("(([model] IS NULL AND @p1 IS NULL) OR [model] = @p1)", screenSql, StringComparison.Ordinal);
        Assert.Contains("[purpose]", screenSql, StringComparison.Ordinal);
        var (_, flowParameters) = AdminDefinitionTables.WriteCommand(Item("workflow", "survey.question", """{"slug":"question-flow"}"""))!.Value;
        Assert.Equal(new object?[] { "survey", "question", "question-flow" }, flowParameters.Take(3).ToArray());
    }

    [Fact]
    public void A_container_that_is_not_served_as_itself_writes_only_its_version_and_references()   // SCRUM-767
    {
        var item = Item("screen", "survey.board", """{"pages":{}}""", new DefinitionRef("form", "survey-new", "form"));
        var (sql, parameters) = AdminDefinitionTables.VersionCommand(item)!.Value;
        Assert.Equal(new object?[] { "survey", null, "board" }, parameters.Take(3).ToArray());
        Assert.DoesNotContain("[admin].[screen]", sql, StringComparison.Ordinal);   // no row of its own: it would be served, and the start would retire it
        Assert.StartsWith("BEGIN TRY BEGIN TRANSACTION; UPDATE [admin].[definition-version] SET [status] = N'retired'", sql, StringComparison.Ordinal);
        Assert.EndsWith("ROLLBACK TRANSACTION; THROW; END CATCH;", sql, StringComparison.Ordinal);
        Assert.Contains("survey-new", parameters);

        // the statements of the history are the ones of a written row, only their parameters have other numbers
        static string[] History(string text) => System.Text.RegularExpressions.Regex.Replace(text[text.IndexOf("UPDATE [admin].[definition-version]", StringComparison.Ordinal)..], "@p[0-9]+", "@p").Split("; ");
        Assert.Equal(History(AdminDefinitionTables.WriteCommand(item)!.Value.Sql), History(sql));
        Assert.Null(AdminDefinitionTables.VersionCommand(Item("page", "survey-list")));
        // every parameter is used, and every one used is there
        var named = System.Text.RegularExpressions.Regex.Matches(sql, "@p([0-9]+)").Select(m => int.Parse(m.Groups[1].Value)).Distinct().Order();
        Assert.Equal(Enumerable.Range(0, parameters.Count), named);
    }

    [Theory]
    [InlineData("workflow", "erm-approval")]
    [InlineData("module", "Survey")]
    [InlineData("page", "survey-list")]
    public void An_old_key_stays_in_the_old_tables(string kind, string key) => Assert.Null(AdminDefinitionTables.WriteCommand(Item(kind, key)));
}
