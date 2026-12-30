using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Expressions;
using PEMS.Application.Numbering;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a screen offers what fits its row: no button to the state the row has, no switch an edit does not save, and a stored word is shown as a text.</summary>
public sealed class OfferedWhereItFitsShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0);

    private static JsonObject Model(string key) => ShippedDefinitions.ContainerPayload("model", key);

    private static bool Holds(string expression, params (string Name, object? Value)[] row)
        => ExpressionCompiler.Compile(expression, ["row"]).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = ShippedRows.Row(row) }, Now));

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => []
    };

    private static bool Offered(string model, string url, params (string Name, object? Value)[] row)
        => Holds((string)Objects(Model(model)["list"]).First(o => (string?)o["url"] == url)["showWhen"]!, row);

    [Theory]
    [InlineData("workspace.discipline-task", "/a/discipline-task-open", "status", "Open")]
    [InlineData("workspace.discipline-task", "/a/discipline-task-in-progress", "status", "InProgress")]
    [InlineData("workspace.discipline-task", "/a/discipline-task-completed", "status", "Completed")]
    [InlineData("core.staged-import-row", "/a/avl-import-row-include", "decision", "Include")]
    [InlineData("core.staged-import-row", "/a/avl-import-row-exclude", "decision", "Exclude")]
    public void A_button_to_the_state_a_row_has_is_not_offered(string model, string url, string field, string state)
    {
        Assert.False(Offered(model, url, (field, state)));
        Assert.True(Offered(model, url, (field, "Another")));
    }

    [Fact]
    public void A_frozen_document_is_not_offered_for_edit()
    {
        Assert.False(Offered("documents.item", "/f/eng-doc-edit?id={id}", ("frozen", true)));
        Assert.True(Offered("documents.item", "/f/eng-doc-edit?id={id}", ("frozen", false)));
    }

    [Theory]
    [InlineData("cartable-tag-edit")]
    [InlineData("cartable-group-create")]
    public void Personal_or_shared_is_chosen_only_for_a_new_record(string form)
    {
        var fields = ShippedDefinitions.Payload("form", form)["fields"]!.AsArray();
        Assert.Contains(fields, f => (string?)f!["name"] == "id" && (bool?)f["hidden"] == true);   // the condition reads it
        var asked = ExpressionCompiler.Compile((string)fields.Single(f => (string?)f!["name"] == "personal")!["visible"]!, ["values"]);
        bool Asks(string? id) => asked.EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["id"] = id } }, Now));
        Assert.True(Asks(null));
        Assert.False(Asks("7"));
    }

    [Fact]
    public void A_task_due_today_is_not_late_yet()
    {
        var late = (string)Objects(Model("workspace.discipline-task")["sources"]).First(o => (string?)o["name"] == "overdue")["expression"]!;
        Assert.False(Holds(late, ("status", "Open"), ("due-date", Now.Date)));
        Assert.True(Holds(late, ("status", "Open"), ("due-date", Now.Date.AddDays(-1))));
        Assert.False(Holds(late, ("status", "Completed"), ("due-date", Now.Date.AddDays(-1))));
    }

    [Fact]
    public void Every_recorded_way_of_a_recovery_and_reason_of_its_failure_has_a_text()
    {
        string[] Words(string field) => [.. Model("core.security-event")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == field)!["choices"]!.AsArray().Select(c => (string)c!["value"]!)];
        Assert.Equal(RecoveryMethods.All.Append("Unknown").Order(StringComparer.Ordinal), Words("method").Order(StringComparer.Ordinal));
        Assert.All(Words("failure-reason"), w => Assert.Equal(w, RecoveryFailureReasons.Normalize(w)));
        Assert.Equal(typeof(RecoveryFailureReasons).GetFields().Length, Words("failure-reason").Length);
    }

    [Fact]
    public void The_edit_of_a_numbering_pattern_names_the_words_it_takes()
    {
        var help = ShippedDefinitions.Payload("form", "numbering-edit")["fields"]!.AsArray().Single(f => (string?)f!["name"] == "pattern")!["helpText"]!;
        Assert.All(new[] { "en", "fa" }, language => Assert.All(
            new[] { NumberingPattern.Seq, NumberingPattern.Year4, NumberingPattern.Year2, NumberingPattern.Project, NumberingPattern.Discipline },
            word => Assert.Contains(word, (string)help[language]!)));
    }
}
