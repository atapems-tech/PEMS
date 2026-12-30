using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B9 of SCRUM-1250): the clone-record effect: a copy of the record without its id, stamps, numbers, status and worked-out fields, linked back to the source, with <c>set</c>
/// worked out over the source; the child rows go under the copy. Pure parts; synthetic slugs only.
/// </summary>
public sealed class ModelFlowCloneTests
{
    private const string StrategyPayload = """
        { "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "numbering": "ST-{seq:3}", "title": { "fa": "کد", "en": "Code" } },
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "version", "type": "number", "title": { "fa": "نسخه", "en": "Version" } },
            { "slug": "previous-version", "type": "lookup", "target": "plan.strategy", "title": { "fa": "نسخه‌ی قبل", "en": "Previous version" } },
            { "slug": "owner", "type": "lookup", "target": "plan.unit", "title": { "fa": "واحد", "en": "Unit" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string TaskPayload = """
        { "fields": [
            { "slug": "strategy", "type": "lookup", "target": "plan.strategy", "title": { "fa": "راهبرد", "en": "Strategy" } },
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } } ] }
        """;

    private const string Workflow = """
        { "slug": "strategy", "model": "strategy",
          "statuses": [
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "initial": true },
            { "slug": "revised", "title": { "en": "Revised", "fa": "بازنگری‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "revise", "title": { "en": "Revise", "fa": "بازنگری" }, "from": [ "approved" ], "to": "revised",
              "effects": [ { "kind": "clone-record", "children": [ { "model": "plan.task", "parent": "strategy" } ], "link": "previous-version", "set": { "version": "record.version + 1" } } ] } ] }
        """;

    private static RecordModel Strategy() => ModelRecords.Parse("plan", "strategy", StrategyPayload);
    private static FlowEffect Effect() => ModelFlow.Parse("plan.strategy", Workflow)!.Transitions.Single().Effects.Single();

    private static readonly Dictionary<string, object?> Source = new()
    {
        ["id"] = 12, ["created-at"] = new DateTime(2026, 1, 2), ["created-by"] = "planner", ["updated-at"] = null, ["row-version"] = new byte[] { 1 },
        ["code"] = "ST-004", ["title"] = "Grow exports", ["version"] = 2, ["previous-version"] = 9, ["owner"] = 5, ["stage"] = "revised",
    };

    [Fact]
    public void The_copy_leaves_out_id_stamps_and_numbers()
    {
        var copy = ModelFlows.Copied(Strategy(), Source);
        Assert.Equal(new[] { "title", "version", "previous-version", "owner" }, copy.Keys);
        Assert.Equal(("Grow exports", 5), ((string?)copy["title"], (int?)copy["owner"]));
    }

    [Theory]
    [InlineData("T-1", 1, "T-1-R1")]
    [InlineData("T-1-R1", 2, "T-1-R2")]
    [InlineData("T-1-R48201733", 1, "T-1-R48201733-R1")]   // a number of before, taken from the clock, stays whole
    [InlineData(null, 1, "")]
    public void A_counted_field_goes_on_with_the_next_number(string? number, int count, string next)
        => Assert.Equal(next, RecordNumbers.Counted(number, "-R", count));

    [Fact]
    public void counted_names_a_text_field_with_its_ending()
    {
        var workflow = Workflow.Replace("\"link\": \"previous-version\"", "\"link\": \"previous-version\", \"counted\": { \"title\": \"-R\" }");
        Assert.Equal([("title", "-R")], ModelFlow.Parse("plan.strategy", workflow)!.Transitions.Single().Effects.Single().Counted);
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(workflow)!.AsObject()));
        Assert.Equal("/transitions/0/effects/0/counted",
            Assert.Single(SlugWorkflowShape.Validate(JsonNode.Parse(workflow.Replace("\"-R\"", "1"))!.AsObject())).Pointer);
    }

    [Fact]
    public void set_is_worked_out_over_the_source()
    {
        var (row, problem) = ModelFlows.CloneOf(Strategy(), 12, Source, Effect(), "planner", ["Plan.Owner"]);
        Assert.Null(problem);
        Assert.Equal(3, row!["version"]);
        Assert.Equal(12, row["previous-version"]);   // the link to the source
        Assert.False(row.ContainsKey("code"));
    }

    [Fact]
    public void link_must_be_a_self_lookup()
    {
        var models = new Dictionary<string, RecordModel> { ["plan.task"] = ModelRecords.Parse("plan", "task", TaskPayload) };
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow)!.AsObject()));
        Assert.Empty(SlugWorkflowShape.CloneAgainstModels(JsonNode.Parse(Workflow)!.AsObject(), Strategy(), models));
        foreach (var link in new[] { "owner", "title", "nothing" })
        {
            var json = Workflow.Replace("\"link\": \"previous-version\"", $"\"link\": \"{link}\"", StringComparison.Ordinal);
            Assert.Equal("/transitions/0/effects/0/link", Assert.Single(SlugWorkflowShape.CloneAgainstModels(JsonNode.Parse(json)!.AsObject(), Strategy(), models)).Pointer);
        }
        Assert.Equal("/transitions/0/effects/0/children/0", Assert.Single(SlugWorkflowShape.CloneAgainstModels(JsonNode.Parse(Workflow)!.AsObject(), Strategy(), new Dictionary<string, RecordModel>())).Pointer);
    }
}
