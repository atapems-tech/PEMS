using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B8 of SCRUM-1250): the update-records effect: the rows of a model matched to this record are changed by <c>set</c> through the update pipeline or moved by their own flow's
/// <c>transition</c>, at most 500, in the step's transaction. Pure parts; synthetic slugs only.
/// </summary>
public sealed class ModelFlowUpdateRecordsTests
{
    private const string StrategyPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "plan", "type": "number", "title": { "fa": "برنامه", "en": "Plan" } },
            { "slug": "note", "type": "text", "maxLength": 200, "title": { "fa": "یادداشت", "en": "Note" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Workflow = """
        { "slug": "strategy", "model": "strategy",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "active", "title": { "en": "Active", "fa": "فعال" } },
            { "slug": "superseded", "title": { "en": "Superseded", "fa": "جایگزین‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "activate", "title": { "en": "Activate", "fa": "فعال‌سازی" }, "from": [ "draft" ], "to": "active",
              "effects": [ { "kind": "update-records", "model": "plan.strategy", "match": { "plan": "plan" }, "where": { "stage": "active" }, "exceptSelf": true, "transition": "supersede" } ] },
            { "slug": "supersede", "title": { "en": "Supersede", "fa": "جایگزینی" }, "from": [ "active" ], "to": "superseded" } ] }
        """;

    private static RecordModel Strategy() => ModelRecords.Parse("plan", "strategy", StrategyPayload);
    private static JsonObject Root(string json = Workflow) => JsonNode.Parse(json)!.AsObject();
    private static IReadOnlyDictionary<string, RecordModel> Models() => new Dictionary<string, RecordModel> { ["plan.strategy"] = Strategy() };

    [Fact]
    public void A_valid_update_records_effect()
    {
        Assert.Empty(SlugWorkflowShape.Validate(Root()));
        Assert.Empty(SlugWorkflowShape.UpdateRecordsAgainstModels(Root(), Strategy(), Models()));
    }

    [Fact]
    public void set_naming_the_status_field_is_refused()
    {
        var json = Workflow.Replace("\"transition\": \"supersede\"", "\"set\": { \"stage\": \"'superseded'\" }", StringComparison.Ordinal);
        Assert.Empty(SlugWorkflowShape.Validate(Root(json)));
        var error = Assert.Single(SlugWorkflowShape.UpdateRecordsAgainstModels(Root(json), Strategy(), Models()));
        Assert.Equal(("/transitions/0/effects/0/set/stage", "status-field"), (error.Pointer, error.Code));
    }

    [Fact]
    public void Both_set_and_transition_are_refused()
    {
        var json = Workflow.Replace("\"transition\": \"supersede\"", "\"transition\": \"supersede\", \"set\": { \"note\": \"'old'\" }", StringComparison.Ordinal);
        Assert.Equal("/transitions/0/effects/0/transition", Assert.Single(SlugWorkflowShape.Validate(Root(json))).Pointer);
        var neither = Workflow.Replace(", \"transition\": \"supersede\"", "", StringComparison.Ordinal);
        Assert.Equal("/transitions/0/effects/0/set", Assert.Single(SlugWorkflowShape.Validate(Root(neither))).Pointer);
    }

    [Fact]
    public void An_unknown_model_is_refused()
    {
        var json = Workflow.Replace("\"model\": \"plan.strategy\", \"match\"", "\"model\": \"plan.goal\", \"match\"", StringComparison.Ordinal);
        Assert.Equal("/transitions/0/effects/0/model", Assert.Single(SlugWorkflowShape.UpdateRecordsAgainstModels(Root(json), Strategy(), Models())).Pointer);
    }

    [Fact]
    public void The_match_builds_the_filter()
    {
        var effect = ModelFlow.Parse("plan.strategy", Workflow)!.Transitions[0].Effects.Single();
        var parameters = new List<object?>();
        var sql = ModelFlows.UpdateRecordsFilter(Strategy(), 7, new Dictionary<string, object?> { ["id"] = 7, ["plan"] = 3 }, Strategy(), effect, "planner", parameters);
        Assert.Equal(" WHERE [stage] = @p0 AND [plan] = @p1 AND [id] <> @p2", sql);
        Assert.Equal(new object?[] { "active", 3, 7 }, parameters);

        var empty = new List<object?>();
        Assert.Contains("[plan] IS NULL", ModelFlows.UpdateRecordsFilter(Strategy(), 7, new Dictionary<string, object?> { ["id"] = 7, ["plan"] = null }, Strategy(), effect, "planner", empty), StringComparison.Ordinal);
    }

    [Fact]
    public void More_than_500_rows_refuses_the_step()
    {
        Assert.Null(ModelFlows.TooManyRecords(500));
        var refused = ModelFlows.TooManyRecords(501);
        Assert.Equal("This step would change 501 records, more than 500; it is refused.", refused!.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
    }
}
