using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B3 of SCRUM-1250): the SLA of a status, the old rule (WorkflowReadModelService.cs:92-108): due is the earliest entry of the status's open tasks plus its hours, overdue when the
/// status is the current one and due is past; escalation is never executed, its role is data. Pure, synthetic slugs only.
/// </summary>
public sealed class ModelFlowSlaTests
{
    private const string Workflow = """
        { "slug": "article", "model": "article",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "review", "title": { "en": "Review", "fa": "بازبینی" }, "slaHours": 240, "escalationRole": "Knowledge.ProcessOwner" },
            { "slug": "published", "title": { "en": "Published", "fa": "منتشرشده" }, "final": true, "slaHours": 24 } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "review" },
            { "slug": "publish", "title": { "en": "Publish", "fa": "انتشار" }, "from": [ "review" ], "to": "published" } ] }
        """;

    private static readonly DateTime Entered = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private static ModelFlow Flow(string json = Workflow) => ModelFlow.Parse("km.article", json)!;
    private static IReadOnlyList<DefinitionFieldError> Validate(string json) => SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject());

    [Fact]
    public void Due_is_the_earliest_open_task_entry_plus_sla_hours()
    {
        var review = Flow().Status("review")!;
        Assert.Equal((240, "Knowledge.ProcessOwner"), (review.SlaHours!.Value, review.EscalationRole));
        Assert.Equal(new DateTime(2026, 12, 11, 8, 0, 0, DateTimeKind.Utc), ModelFlow.Due(review, [Entered.AddHours(5), Entered, Entered.AddDays(1)]));
    }

    [Fact]
    public void No_sla_means_no_due()
        => Assert.Null(ModelFlow.Due(Flow().Status("draft"), [Entered]));

    [Fact]
    public void A_final_status_has_no_due()
        => Assert.Null(ModelFlow.Due(Flow().Status("published"), [Entered]));

    [Fact]
    public void A_status_with_no_open_task_has_no_due()
        => Assert.Null(ModelFlow.Due(Flow().Status("review"), []));   // a record from before the task table (or before the cut-over)

    [Fact]
    public void Overdue_when_now_is_past_due()
    {
        var due = ModelFlow.Due(Flow().Status("review"), [Entered]);
        Assert.False(ModelFlow.Overdue(due, Entered.AddHours(239)));
        Assert.False(ModelFlow.Overdue(due, Entered.AddHours(240)));   // due < now, as the old IsOverdue
        Assert.True(ModelFlow.Overdue(due, Entered.AddHours(241)));
        Assert.False(ModelFlow.Overdue(null, Entered.AddYears(1)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("8761")]
    [InlineData("\"240\"")]
    [InlineData("2.5")]
    public void slaHours_outside_1_to_8760_is_refused(string value)
    {
        var errors = Validate(Workflow.Replace("\"slaHours\": 240", "\"slaHours\": " + value));
        Assert.Equal("/statuses/1/slaHours", Assert.Single(errors).Pointer);
        Assert.Empty(Validate(Workflow.Replace("\"slaHours\": 240", "\"slaHours\": 8760")));
        Assert.Equal("/statuses/1/escalationRole", Assert.Single(Validate(Workflow.Replace("\"Knowledge.ProcessOwner\"", "7"))).Pointer);
    }

    [Fact]
    public void The_stage_rows_carry_due_and_overdue()
    {
        var rows = ModelWorkflowProvider.Rows(Flow(), 4, "review", "en", "stages", [], [], null, [Entered], Entered.AddDays(11)).Cast<Dictionary<string, object?>>().ToList();
        var review = rows.Single(r => (string?)r["key"] == "review");
        Assert.Equal(("current", (int?)240, "Knowledge.ProcessOwner", Clock.Local(new DateTime(2026, 12, 11, 8, 0, 0)).ToString("s"), true),
            ((string?)review["state"], (int?)review["slaHours"], (string?)review["escalationRole"], (string?)review["due"], (bool)review["overdue"]!));
        var draft = rows.Single(r => (string?)r["key"] == "draft");
        Assert.Equal(((string?)null, false), ((string?)draft["due"], (bool)draft["overdue"]!));

        var early = ModelWorkflowProvider.Rows(Flow(), 4, "review", "en", "stages", [], [], null, [Entered], Entered.AddDays(2)).Cast<Dictionary<string, object?>>().Single(r => (string?)r["key"] == "review");
        Assert.False((bool)early["overdue"]!);
    }
}
