using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1069: a flow whose approval route is worked out before the first step: facts read beside the record, a route check that refuses or takes another transition, a required comment, a transition
/// its gate decides, and the effects of entering a status. Pure parts with a fake resolver; synthetic slugs only.
/// </summary>
public sealed class FlowRouteTests
{
    private const string Workflow = """
        { "slug": "request", "model": "request",
          "facts": { "NeedsReview": { "lookup": "area", "field": "needs-review", "none": true }, "Region": { "field": "region" } },
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "blocked", "title": { "en": "Blocked", "fa": "متوقف" } },
            { "slug": "manager", "title": { "en": "Manager", "fa": "مدیر" }, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } },
            { "slug": "review", "title": { "en": "Review", "fa": "بررسی" }, "responsible": { "kind": "responsibility", "key": "Reviewer", "when": "record['NeedsReview'] == true", "skip": "accept" } },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "manager", "roles": [ "Desk.Requester" ],
              "route": { "otherwise": "block", "states": [ "NO_MANAGER" ], "reason": "block-reason", "explain": "Desk.Admin" } },
            { "slug": "block", "title": { "en": "Block", "fa": "توقف" }, "from": [ "draft" ], "to": "blocked", "roles": [ "Desk.Requester" ] },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "manager" ], "to": "review" },
            { "slug": "accept", "title": { "en": "Accept", "fa": "پذیرش" }, "from": [ "review" ], "to": "done" },
            { "slug": "send-back", "title": { "en": "Send back", "fa": "برگشت" }, "from": [ "manager", "review" ], "to": "draft", "comment": "required" } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string json) => SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject());
    private static ModelFlow Flow(string json = Workflow) => ModelFlow.Parse("desk.request", json)!;

    private sealed class Entry(Dictionary<string, FlowResolution> answers) : IFlowEntry
    {
        public Task<FlowResolution> ResolveAsync(FlowStatus status, CancellationToken ct)
            => Task.FromResult(answers.GetValueOrDefault(status.Slug) ?? new FlowResolution(FlowResolutionKind.Resolved, "RESOLVED", [new FlowCandidate(7, true, "Position")]));
        public Task CloseAsync(string left, CancellationToken ct) => throw new InvalidOperationException("The route check writes nothing.");
        public Task OpenAsync(FlowStatus status, FlowResolution? resolution, CancellationToken ct) => throw new InvalidOperationException("The route check writes nothing.");
        public Task<ActionOutcome?> SkipAsync(FlowStatus status, FlowTransition skip, string reason, CancellationToken ct) => throw new InvalidOperationException("The route check writes nothing.");
    }

    private static FlowResolution Failed(string state, string? details = null) => new(FlowResolutionKind.Failed, state, [], null, details);

    [Fact]
    public void A_flow_with_facts_a_route_and_a_required_comment_is_accepted_and_read()
    {
        Assert.Empty(Validate(Workflow));
        var flow = Flow();
        Assert.Equal(["NeedsReview", "Region"], flow.Facts.Select(f => f.Name));
        Assert.Equal(("needs-review", "area"), (flow.Facts[0].Field, flow.Facts[0].Lookup));
        Assert.Equal(true, ModelFlowRouting.Plain(flow.Facts[0].None));
        var submit = flow.Transitions.Single(t => t.Slug == "submit");
        Assert.Equal(("block", "block-reason", "Desk.Admin"), (submit.Route!.Otherwise, submit.Route.Reason, submit.Route.Explain));
        Assert.Equal(["NO_MANAGER"], submit.Route.States);
        Assert.Null(flow.Transitions.Single(t => t.Slug == "approve").Route);
    }

    [Theory]
    [InlineData("\"otherwise\": \"block\"", "\"otherwise\": \"nowhere\"", "/transitions/0/route/otherwise")]
    [InlineData("\"otherwise\": \"block\"", "\"otherwise\": \"approve\"", "/transitions/0/route/otherwise")]
    [InlineData("\"states\": [ \"NO_MANAGER\" ]", "\"states\": []", "/transitions/0/route/states")]
    [InlineData("\"otherwise\": \"block\", ", "", "/transitions/0/route/reason")]
    [InlineData("\"explain\": \"Desk.Admin\"", "\"explains\": \"Desk.Admin\"", "/transitions/0/route/explains")]
    [InlineData("\"comment\": \"required\"", "\"comment\": \"maybe\"", "/transitions/4/comment")]
    [InlineData("\"comment\": \"required\"", "\"by\": \"gate\"", "/transitions/4/by")]
    [InlineData("\"field\": \"region\"", "\"lookup\": \"area\"", "/facts/Region/field")]
    public void A_wrong_route_fact_or_comment_is_refused_at_its_place(string good, string bad, string pointer)
        => Assert.Contains(Validate(Workflow.Replace(good, bad, StringComparison.Ordinal)), e => e.Pointer == pointer);

    [Fact]
    public void A_fact_stands_beside_the_fields_and_never_hides_one()
    {
        var row = new Dictionary<string, object?> { ["id"] = 3, ["region"] = "north" };
        var all = ModelFlowRouting.With(row, new Dictionary<string, object?> { ["NeedsReview"] = true, ["region"] = "south" });
        Assert.Equal((true, "north"), ((bool)all["NeedsReview"]!, (string)all["region"]!));
        Assert.Same(row, ModelFlowRouting.With(row, new Dictionary<string, object?>()));
    }

    [Fact]
    public async Task The_route_is_clear_when_every_responsible_status_has_someone_or_is_skipped()
    {
        var flow = Flow();
        var ahead = await ModelFlowRouting.AheadAsync(flow, flow.Transitions[0].Route!, new Entry(new() { ["review"] = new(FlowResolutionKind.Skipped, "CONDITION", [], "CONDITION") }), default);
        Assert.Empty(ahead.Failed);
        Assert.Null(ahead.Blocked);
    }

    [Fact]
    public async Task A_named_state_blocks_with_the_issue_of_the_organisation_and_another_failure_is_listed()
    {
        var flow = Flow();
        var route = flow.Transitions[0].Route!;
        var blocked = await ModelFlowRouting.AheadAsync(flow, route, new Entry(new() { ["manager"] = Failed("NO_MANAGER", "{\"OrganizationIssue\":\"MissingManager\"}") }), default);
        Assert.Equal((0, "MissingManager"), (blocked.Failed.Count, blocked.Blocked));
        Assert.Equal("NO_MANAGER", (await ModelFlowRouting.AheadAsync(flow, route, new Entry(new() { ["manager"] = Failed("NO_MANAGER", "not json") }), default)).Blocked);

        var both = await ModelFlowRouting.AheadAsync(flow, route, new Entry(new() { ["manager"] = Failed("NO_MANAGER"), ["review"] = Failed("NO_POOL") }), default);
        Assert.Equal(("review", "NO_POOL"), (both.Failed.Single().Status.Slug, both.Failed.Single().State));
        string Text(bool explain, string culture) => ModelFlowRouting.Refusal(both.Failed, explain).Resolve(CultureInfo.GetCultureInfo(culture));
        Assert.Equal("No one can take these steps: Review.", Text(false, "en"));
        Assert.Equal("No one can take these steps: Review (NO_POOL).", Text(true, "en"));   // the state only for who may see it
        Assert.Contains("بررسی", Text(false, "fa"));
    }
}
