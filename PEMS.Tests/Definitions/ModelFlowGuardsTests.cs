using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B5 of SCRUM-1250): transition guards are record rules of the model (RecordRules: values, counts, lookups, settings), checked by RecordRules.Validate with the pointers rebased
/// from <c>/rules</c> to <c>/transitions/t/guards</c>, started by RecordRules.Problems and run by RecordRules.CheckAsync; a guard that holds refuses the step with its message. Pure, synthetic slugs.
/// </summary>
public sealed class ModelFlowGuardsTests
{
    private const string DocumentPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } },
            { "slug": "work-order", "type": "lookup", "target": "shop.order", "title": { "fa": "دستور کار", "en": "Work order" } } ] }
        """;

    private const string HoldPayload = """
        { "fields": [
            { "slug": "document", "type": "lookup", "target": "docs.document", "title": { "fa": "سند", "en": "Document" } },
            { "slug": "reason", "type": "text", "maxLength": 200, "title": { "fa": "دلیل", "en": "Reason" } } ] }
        """;

    private const string Guards = """
        [ { "when": "counts.holds > 0", "counts": { "holds": { "recordType": "docs.hold", "parent": "document", "where": { "is-active": true } } },
            "message": { "fa": "سند نگه‌داشت فعال دارد.", "en": "The document has an active hold." } },
          { "when": "lookups.order.stage != 'released'", "lookups": { "order": "work-order" },
            "message": { "fa": "دستور کار آزاد نشده است.", "en": "The work order is not released." } } ]
        """;

    private static string Workflow(string guards = Guards) => """
        { "slug": "document", "model": "document",
          "statuses": [
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "initial": true },
            { "slug": "issued", "title": { "en": "Issued", "fa": "صادرشده" }, "final": true } ],
          "transitions": [
            { "slug": "issue", "title": { "en": "Issue", "fa": "صدور" }, "from": [ "approved" ], "to": "issued", "guards": GUARDS } ] }
        """.Replace("GUARDS", guards, StringComparison.Ordinal);

    private static RecordType Document() => ModelRecords.Parse("docs", "document", DocumentPayload);
    private static RecordType Hold() => ModelRecords.Parse("docs", "hold", HoldPayload);
    private static IReadOnlyList<DefinitionFieldError> AgainstModel(string json) => SlugWorkflowShape.AgainstModel(JsonNode.Parse(json)!.AsObject(), Document());
    private static IReadOnlyList<RecordRule> Parsed(string guards = Guards) => ModelFlow.Parse("docs.document", Workflow(guards))!.Transitions.Single().Guards;
    private static string En(RecordRule rule) => RecordRules.MessageOf(rule).Resolve(CultureInfo.GetCultureInfo("en"));

    [Fact]
    public void Guards_are_record_rules_of_the_model()
    {
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow())!.AsObject()));
        Assert.Empty(AgainstModel(Workflow()));
        var guards = Parsed();
        Assert.Equal(2, guards.Count);
        Assert.Equal(("holds", "docs.hold", "document"), (guards[0].Counts[0].Name, guards[0].Counts[0].RecordType, guards[0].Counts[0].Parent));
        Assert.Equal("work-order", guards[1].Lookups["order"]);
    }

    [Fact]
    public void A_guard_with_no_message_is_refused_at_its_rebased_pointer()
    {
        var errors = AgainstModel(Workflow("""[ { "when": "counts.holds > 0", "counts": { "holds": { "recordType": "docs.hold", "parent": "document" } } } ]"""));
        var error = Assert.Single(errors);
        Assert.Equal(("/transitions/0/guards/0/message", "required"), (error.Pointer, error.Code));   // RecordRules' /rules/0/message
    }

    [Fact]
    public void Guards_that_are_no_list_are_refused_at_the_transition()
        => Assert.Equal("/transitions/0/guards", Assert.Single(AgainstModel(Workflow("{}"))).Pointer);   // RecordRules' /rules

    [Fact]
    public void Lookups_naming_a_field_that_is_no_lookup_are_refused()
    {
        var errors = AgainstModel(Workflow(Guards.Replace("\"order\": \"work-order\"", "\"order\": \"title\"", StringComparison.Ordinal)));
        Assert.Equal("/transitions/0/guards/1/lookups/order", Assert.Single(errors).Pointer);
    }

    [Fact]
    public void Counts_naming_an_unknown_model_is_a_start_problem()
    {
        var flow = ModelFlow.Parse("docs.document", Workflow())!;
        var all = new Dictionary<string, RecordType> { ["docs.document"] = Document(), ["docs.hold"] = Hold(), ["shop.order"] = ModelRecords.Parse("shop", "order", """{ "fields": [] }""") };
        Assert.Empty(SlugWorkflowShape.GuardProblems(flow, Document(), all));
        all.Remove("docs.hold");
        var (index, problem) = Assert.Single(SlugWorkflowShape.GuardProblems(flow, Document(), all));
        Assert.Equal(0, index);
        Assert.StartsWith("transition issue: ", problem, StringComparison.Ordinal);
        Assert.Contains("'docs.hold' of the count 'holds' does not exist", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_holding_guard_disables_the_step_with_its_message()
    {
        var guards = Parsed().Take(1).ToList();
        var counts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> { [guards[0]] = new Dictionary<string, object?> { ["holds"] = 1d } };
        var broken = RecordRules.Broken(guards, new Dictionary<string, object?> { ["title"] = "Plan" }, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts, DateTime.Today);
        Assert.Equal("The document has an active hold.", En(broken!));
        counts[guards[0]] = new Dictionary<string, object?> { ["holds"] = 0d };
        Assert.Null(RecordRules.Broken(guards, new Dictionary<string, object?>(), new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts, DateTime.Today));
    }

    private static RecordRule? WithOrder(IReadOnlyDictionary<string, object?>? order)
    {
        var guards = Parsed().Skip(1).ToList();
        var looked = new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>
        {
            [guards[0]] = order is null ? new Dictionary<string, IReadOnlyDictionary<string, object?>>() : new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["order"] = order },
        };
        return RecordRules.Broken(guards, new Dictionary<string, object?> { ["work-order"] = 9 }, new Dictionary<string, IReadOnlyDictionary<string, object?>>(),
            new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Today, looked);
    }

    [Fact]
    public void A_parent_in_another_status_disables_the_step()
    {
        Assert.Equal("The work order is not released.", En(WithOrder(new Dictionary<string, object?> { ["stage"] = "draft" })!));
        Assert.Null(WithOrder(new Dictionary<string, object?> { ["stage"] = "released" }));
    }

    [Fact]
    public void A_missing_parent_does_not_apply_the_guard()
        => Assert.Null(WithOrder(null));   // the documented RecordRules behaviour (requireActive, A6, is the stricter choice on the lookup)

    [Fact]
    public void The_detail_screen_shows_a_held_step_disabled_with_the_message()
    {
        var flow = ModelFlow.Parse("docs.document", Workflow())!;
        var issue = flow.Transitions.Single();
        var check = new FlowCheck(false, true, RecordRules.MessageOf(issue.Guards[0]));
        var row = (Dictionary<string, object?>)ModelWorkflowProvider.Rows(flow, 5, "approved", "fa", "actions", [(issue, check)], []).Single();
        Assert.Equal((false, "سند نگه‌داشت فعال دارد."), ((bool)row["allowed"]!, (string?)row["deniedReason"]));
    }

    [Fact]
    public void A_transition_without_guards_is_unchanged()
    {
        var plain = ModelFlow.Parse("docs.document", Workflow().Replace(", \"guards\": " + Guards, "", StringComparison.Ordinal))!;
        Assert.Empty(plain.Transitions.Single().Guards);
        Assert.Empty(SlugWorkflowShape.GuardProblems(plain, Document(), new Dictionary<string, RecordType>()));
    }
}
