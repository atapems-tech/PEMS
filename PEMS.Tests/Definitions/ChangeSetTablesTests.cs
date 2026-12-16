using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1257 (W2-A of SCRUM-1250, design §3.4a, §3.4c): the change sets in [admin].[change-set], their drafts in [admin].[definition-version], and the publish scope.</summary>
public sealed class ChangeSetTablesTests
{
    private static Dictionary<string, ModelTable> Tables() => AdminModule.ShippedModels().Select(ModelTable.From).OfType<ModelTable>().ToDictionary(t => t.Slug, StringComparer.Ordinal);

    private static HashSet<string> Columns(string table) => Tables()[table].Fields.Select(f => f.Slug).Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> Inserted(string sql, string table)
        => Regex.Matches(sql, @"INSERT INTO \[admin\]\.\[" + Regex.Escape(table) + @"\] \(([^)]*)\)").SelectMany(m => m.Groups[1].Value.Split(',')).Select(c => c.Trim().Trim('[', ']'));

    [Fact]
    public void The_statuses_are_the_choices_of_the_change_set_model()
    {
        var model = AdminModule.ShippedModels().Single(d => d.Key == "admin.change-set");
        foreach (var status in ChangeSetStatus.All) Assert.Contains($"\"slug\":\"{status}\"", model.PayloadJson.Replace(" ", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void The_open_set_and_the_draft_batches_name_only_columns_of_the_admin_models()
    {
        Assert.All(Inserted(ChangeSetTables.OpenSetSql, "change-set"), c => Assert.Contains(c, Columns("change-set")));
        Assert.All(Inserted(ChangeSetTables.TrackSql, "definition-version"), c => Assert.Contains(c, Columns("definition-version")));
        Assert.Contains("[change-set]", ChangeSetTables.TrackSql, StringComparison.Ordinal);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", ChangeSetTables.OpenSetSql, StringComparison.Ordinal);   // two saves at once make one set
    }

    [Fact]
    public void The_status_of_a_version_is_a_parameter_never_a_text_in_the_sql()   // SCRUM-1282
    {
        Assert.Contains("[version] = @p4 AND [status] = @p10;", ChangeSetTables.TrackSql, StringComparison.Ordinal);                  // the update finds the draft
        Assert.Contains("VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p10, @p8, @p7, @p9);", ChangeSetTables.TrackSql, StringComparison.Ordinal);   // the insert writes it
        var source = File.ReadAllText(Path.Combine(PEMS.Tests.TestSupport.SupportedReleases.RepoRoot(), "PEMS.Persistence", "Definitions", "ChangeSetTables.cs"));
        foreach (var status in ChangeSetItemStatus.All) Assert.DoesNotContain($"N'{status}'", source, StringComparison.Ordinal);
    }

    [Fact]
    public void A_publish_names_who_published_and_moves_only_from_the_given_statuses()
    {
        var (sql, parameters) = ChangeSetTables.StatusCommand(7, [ChangeSetStatus.Open, ChangeSetStatus.Ready], ChangeSetStatus.Published, "admin");
        Assert.Contains("[published-by] = @p2, [published-at] = SYSUTCDATETIME()", sql, StringComparison.Ordinal);
        Assert.EndsWith("[status] IN (@p3, @p4);", sql, StringComparison.Ordinal);
        Assert.Equal(new object?[] { 7, "published", "admin", "open", "ready" }, parameters);

        var (ready, _) = ChangeSetTables.StatusCommand(7, [ChangeSetStatus.Open], ChangeSetStatus.Ready, "editor");
        Assert.DoesNotContain("[published-by]", ready, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("module", "survey", null, "survey", 0)]
    [InlineData("model", "survey", null, "question", 1)]
    [InlineData("workflow", "survey", "question", "question-flow", 2)]
    [InlineData("screen", "survey", "question", "board", 3)]
    public void An_item_knows_its_key_its_reference_and_its_publishing_order(string kind, string module, string? model, string slug, int order)
    {
        var item = new ChangeSetItem(1, kind, module, model, slug, 2, "draft", "{}", "", null, "editor", DateTime.UtcNow, null, null);
        Assert.Equal($"core:{kind}:{item.Key}", item.Reference);
        Assert.Equal(order, ChangeSetTables.Order(kind));
        Assert.Equal(kind == "workflow" ? "survey.question" : Slug.KeyOf(kind, module, model, slug), item.Key);
    }

    [Fact]
    public void A_workflow_is_addressed_by_its_own_slug_as_the_writer_writes_it()
    {
        Assert.True(AdminDefinitionTables.TryAddress("workflow", "survey.question", """{"slug":"question-flow"}""", out var module, out var model, out var slug));
        Assert.Equal(("survey", "question", "question-flow"), (module, model, slug));
        Assert.True(AdminDefinitionTables.TryAddress("model", "survey.question", "{}", out _, out var none, out var own));
        Assert.Null(none);
        Assert.Equal("question", own);
        Assert.False(AdminDefinitionTables.TryAddress("page", "survey-list", "{}", out _, out _, out _));
        Assert.False(AdminDefinitionTables.TryAddress("workflow", "erm-approval", "{}", out _, out _, out _));   // an old key stays outside the change sets
    }

    [Fact]
    public void The_publish_scope_collects_problems_and_ends_with_its_block()
    {
        Assert.Null(DefinitionPublishScope.Current);
        using (var outer = DefinitionPublishScope.Begin(3))
        {
            Assert.Same(outer, DefinitionPublishScope.Current);
            using (var inner = DefinitionPublishScope.Begin(4)) { inner.Fail("x"); Assert.Equal(4, DefinitionPublishScope.Current!.ChangeSet); }
            Assert.Same(outer, DefinitionPublishScope.Current);
            Assert.Empty(outer.Problems);
        }
        Assert.Null(DefinitionPublishScope.Current);
    }

    [Fact]
    public void The_default_name_is_the_owner_and_the_day()
        => Assert.Equal("editor 2026-12-11", ChangeSetTables.DefaultName("editor", new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc)));
}
