using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, store requisition): spec tests of the flow effects allocate, consume, release and settle (<see cref="RecordAllocations"/>, their pure parts and their definition
/// check), and light tests over the shipped definitions in place of the deleted store requisition lifecycle service and its page operations. No database.
/// </summary>
public sealed class StoreRequisitionShippedTests
{
    private static RecordAllocations.Held Held(int id, decimal quantity, decimal consumed = 0m, int? line = 1) => new(id, line, quantity, consumed);

    // ------------------------------------------------------------------ the effects, pure parts

    [Theory]
    [InlineData(10, 0, 10)]
    [InlineData(10, 4, 6)]
    [InlineData(10, 10, 0)]
    [InlineData(10, 12, 0)]
    public void Allocate_holds_only_what_the_line_still_needs(int target, int held, int needed)
        => Assert.Equal(needed, RecordAllocations.Needed(target, held == 0 ? [] : [Held(1, held)]));

    [Fact]
    public void Consume_takes_from_the_oldest_allocation_first()
    {
        var (takes, problem) = RecordAllocations.Plan(7m, 10m, 0m, [Held(2, 5m), Held(1, 4m)]);

        Assert.Null(problem);
        Assert.Equal(new[] { (1, 4m), (2, 3m) }, takes.Select(t => (t.Allocation.Id, t.Take)).ToArray());
    }

    [Theory]
    [InlineData(-1, 10, 0, "negative")]
    [InlineData(6, 10, 0, "overHeld")]     // only 5 are held
    [InlineData(5, 10, 6, "overCap")]      // 6 issued + 5 goes beyond the 10 of the line
    public void Consume_refuses_a_negative_amount_more_than_held_and_more_than_the_line(int asked, int cap, int issued, string problem)
        => Assert.Equal(problem, RecordAllocations.Plan(asked, cap, issued, [Held(1, 5m)]).Problem);

    [Fact]
    public void Consume_of_nothing_takes_nothing_without_a_problem()
    {
        var (takes, problem) = RecordAllocations.Plan(0m, 10m, 0m, [Held(1, 5m)]);

        Assert.Null(problem);
        Assert.Empty(takes);
    }

    [Theory]
    [InlineData(5, 2, false, "partial")]
    [InlineData(5, 5, false, "full")]
    [InlineData(5, 2, true, "full")]        // a release after a partial take: what was taken stays taken
    [InlineData(5, 0, true, "released")]
    public void An_allocation_ends_partial_full_or_released(int quantity, int consumed, bool released, string status)
        => Assert.Equal(status, RecordAllocations.StatusKey(quantity, consumed, released));

    [Fact]
    public void A_refusal_reads_the_text_of_the_effect_with_its_placeholders_else_the_engine_text()
    {
        var effect = new JsonObject { ["texts"] = new JsonObject { ["short"] = new JsonObject { ["en"] = "No stock for line {line}.", ["fa"] = "موجودی ردیف {line} کافی نیست." } } };
        var fill = new Dictionary<string, string?> { ["line"] = "7" };

        Assert.Equal("No stock for line 7.", RecordAllocations.Text(effect, "short", fill).Texts["en"]);
        Assert.Equal("موجودی ردیف 7 کافی نیست.", RecordAllocations.Text(effect, "short", fill).Texts["fa"]);
        Assert.Contains("7", RecordAllocations.Text(effect, "negative", fill).Texts["en"]);
    }

    [Fact]
    public void The_definition_check_names_what_an_effect_lacks()
    {
        var errors = new List<DefinitionFieldError>();
        RecordAllocations.Validate(new JsonObject { ["kind"] = "consume", ["lines"] = new JsonObject { ["model"] = "shop.line", ["parent"] = "order", ["quantity"] = "line.asked +" } }, "/e", errors);

        Assert.Contains(errors, e => e.Pointer == "/e/lines/quantity" && e.Code == "expression");
        Assert.Contains(errors, e => e.Pointer == "/e/balance");
        Assert.Contains(errors, e => e.Pointer == "/e/allocation");
        Assert.Contains(errors, e => e.Pointer == "/e/lines/issued");

        errors.Clear();
        RecordAllocations.Validate(new JsonObject { ["kind"] = "settle", ["none"] = new JsonObject { ["model"] = "shop.line", ["parent"] = "order", ["when"] = "line.issued < line.asked" } }, "/e", errors);
        Assert.Equal(new[] { "/e/to" }, errors.Select(e => e.Pointer).ToArray());
    }

    [Fact]
    public void A_ledger_row_may_read_the_texts_of_its_effect()
    {
        var errors = new List<DefinitionFieldError>();
        RecordAllocations.Validate(new JsonObject { ["kind"] = "allocate", ["ledger"] = new JsonObject { ["model"] = "shop.movement",
            ["values"] = new JsonObject { ["reason"] = "fillTokens(step.texts.why, 'number', record.number)", ["wrong"] = "steps.why" } } }, "/e", errors);

        Assert.DoesNotContain(errors, e => e.Pointer == "/e/ledger/values/reason");
        Assert.Contains(errors, e => e.Pointer == "/e/ledger/values/wrong" && e.Code == "expression");
    }

    // ------------------------------------------------------------------ the shipped definitions

    private static JsonObject Flow => ShippedDefinitions.Load("workflow", "warehouse.store-requisition")["payload"]!.AsObject();

    private static Dictionary<string, JsonObject> Transitions => Flow["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    private static string[] Kinds(JsonObject transition) => transition["effects"]!.AsArray().Select(e => e!["kind"]!.GetValue<string>()).ToArray();

    [Theory]
    [InlineData("store-requisition")]
    [InlineData("store-requisition-line")]
    [InlineData("store-requisition-history")]
    [InlineData("reservation")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(ModelRecords.Parse("warehouse", slug, ShippedDefinitions.Payload("model", "warehouse." + slug).ToJsonString()).Fields);

    [Fact]
    public void The_flow_passes_the_definition_check_and_parses_with_the_effects_as_written()
    {
        var errors = SlugWorkflowShape.Validate(Flow).ToList();
        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => e.Pointer + " " + e.Message)));

        var flow = ModelFlow.Parse("warehouse.store-requisition", Flow.ToJsonString());
        Assert.NotNull(flow);
        Assert.Equal(new[] { "draft", "submitted", "approved", "reserved", "partially-issued", "issued", "closed", "rejected", "cancelled" }, flow!.Statuses.Select(s => s.Slug).ToArray());
        Assert.All(flow.Transitions.SelectMany(t => t.Effects).Where(e => RecordAllocations.IsKind(e.Kind)), e => Assert.NotNull(e.Raw));
    }

    [Fact]
    public void The_steps_are_the_transition_table_of_the_deleted_service()
    {
        var t = Transitions;
        string Step(string slug) => string.Join(", ", t[slug]["from"]!.AsArray().Select(f => f!.GetValue<string>())) + " > " + t[slug]["to"]!.GetValue<string>();

        Assert.Equal("draft > submitted", Step("submit"));
        Assert.Equal("submitted > approved", Step("approve"));
        Assert.Equal("approved > reserved", Step("reserve"));
        Assert.Equal("reserved, partially-issued > partially-issued", Step("issue"));
        Assert.Equal("issued > closed", Step("close"));
        Assert.Equal("reserved, partially-issued > closed", Step("close-short"));
        Assert.Equal("draft, submitted, approved > rejected", Step("reject"));
        Assert.Equal("draft, submitted, approved, reserved > cancelled", Step("cancel"));
        Assert.Equal("submitted > submitted", Step("set-approved"));
    }

    [Fact]
    public void Reserve_allocates_issue_consumes_and_settles_and_every_end_releases_and_each_step_writes_its_history_row()
    {
        var t = Transitions;

        Assert.Equal(new[] { "allocate", "create-record" }, Kinds(t["reserve"]));
        Assert.Equal(new[] { "consume", "settle", "create-record" }, Kinds(t["issue"]));
        Assert.Equal("issued", t["issue"]["effects"]![1]!["to"]!.GetValue<string>());
        Assert.Equal("param:line", t["issue"]["effects"]![0]!["only"]!.GetValue<string>());
        foreach (var end in new[] { "close", "close-short", "reject", "cancel" }) Assert.Equal(new[] { "release", "create-record" }, Kinds(t[end]));
        Assert.All(t.Values, step =>
        {
            var history = step["effects"]!.AsArray().Last()!;
            Assert.Equal("warehouse.store-requisition-history", history["model"]!.GetValue<string>());
            Assert.Equal("step.toValue", history["values"]!["to-status"]!.GetValue<string>());
        });
    }

    [Fact]
    public void Each_step_asks_the_role_action_the_service_asked_and_the_requester_may_not_approve_set_quantities_or_issue()
    {
        var gates = ShippedDefinitions.Payload("model", "warehouse.store-requisition")["gates"]!.AsObject();
        var asked = new Dictionary<string, string>
        {
            ["submit"] = "Submit", ["set-approved"] = "SetApprovedQuantity", ["approve"] = "Approve", ["reserve"] = "Reserve", ["issue"] = "Issue", ["close"] = "Close", ["close-short"] = "CloseShort",
            ["reject"] = "Reject", ["cancel"] = "Cancel",
        };
        foreach (var (slug, step) in Transitions)
        {
            Assert.Equal(slug, step["gate"]!.GetValue<string>());
            Assert.Equal("StoreRequisition." + asked[slug], gates[slug]!["permission"]!.GetValue<string>());
            Assert.True(gates[slug]!["where"]!["activeEmployee"]!.GetValue<bool>());
            Assert.Equal(slug is "approve" or "set-approved" or "issue", step["condition"]?.GetValue<string>() == "user.employee != record['requested-by']");
        }
    }

    [Fact]
    public void Approve_needs_a_positive_line_and_writes_the_requested_quantity_where_none_was_set()
    {
        var approve = Transitions["approve"];

        Assert.Equal("counts.unset == 0 and counts.positive == 0", approve["guards"]![0]!["when"]!.GetValue<string>());
        Assert.Equal("row['requested-quantity']", approve["effects"]![0]!["set"]!["approved-quantity"]!.GetValue<string>());
        Assert.Equal(new[] { "approved-by", "approved-date" }, approve["effects"]!.AsArray().Where(e => e!["kind"]!.GetValue<string>() == "set-field").Select(e => e!["field"]!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void A_line_asks_more_than_zero_stays_within_the_requested_quantity_and_is_added_to_a_draft_only()
    {
        var rules = ShippedDefinitions.Payload("model", "warehouse.store-requisition-line")["rules"]!;

        Assert.Equal(4, rules.AsArray().Count);
        Assert.Equal("create", rules[3]!["on"]!.GetValue<string>());
        Assert.Equal("lookups.requisition.state != 'draft'", rules[3]!["when"]!.GetValue<string>());
    }

    [Fact]
    public void The_service_and_its_operations_are_gone_and_the_models_own_the_sources_and_actions_of_the_pages()
    {
        var web = typeof(RecordAllocations).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.Warehouse.StoreRequisitionLifecycleService"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Warehouse.StoreRequisitionFunctions"));
        Assert.Null(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly.GetType("PEMS.Application.Interfaces.IStoreRequisitionLifecycleService"));

        foreach (var key in new[] { "store-requisitions-grid", "store-requisition-detail", "store-requisition-lines", "store-requisition-history", "store-requisition-warehouses", "store-requisition-materials" })
            Assert.True(ShippedDefinitions.Exists("data-source", key), key);
        foreach (var key in new[] { "store-requisition-create", "store-requisition-add-line", "store-requisition-advance", "store-requisition-reject", "store-requisition-cancel",
                     "store-requisition-close-short", "store-requisition-issue-all", "store-requisition-issue-line", "store-requisition-set-approved" })
            Assert.True(ShippedDefinitions.Exists("action", key), key);
        foreach (var screen in new[] { "store-requisitions", "store-requisition-details" })
            Assert.DoesNotContain("\"service\":\"StoreRequisition\"", ShippedDefinitions.Load("page", screen).ToJsonString());
        Assert.Equal("submit,approve,reserve,issue,close",
            ShippedDefinitions.Load("action", "store-requisition-advance")["payload"]!["parameters"]!["steps"]![0]!["values"]!["transition"]!.GetValue<string>()["literal:".Length..]);
    }
}
