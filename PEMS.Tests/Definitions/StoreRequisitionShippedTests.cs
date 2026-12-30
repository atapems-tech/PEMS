using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the flow effects allocate, consume, release and settle (<see cref="RecordAllocations"/>, their pure parts and their definition check), and the
/// life of a store requisition: who takes each step, what is held, issued and released, what a line refuses. No database.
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

    private static JsonObject Flow => ShippedDefinitions.Load("flow", "warehouse.store-requisition")["payload"]!.AsObject();

    private static Dictionary<string, JsonObject> Transitions => Flow["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    private static string[] Kinds(JsonObject transition) => transition["effects"]!.AsArray().Select(e => e!["kind"]!.GetValue<string>()).ToArray();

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
    public void Each_step_asks_its_own_permission_and_the_requester_may_not_approve_set_quantities_or_issue()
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
            Assert.Equal(slug is "approve" or "set-approved" or "issue", (string?)step["deny"]?[0]?["when"] == "user.employee != null and user.employee == row['requested-by']");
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

    /// <summary>The field of the first rule that refuses the line, or null; <paramref name="stored"/>: an edit; <paramref name="state"/>: the status of the requisition it is added to.</summary>
    private static string? Refused(Dictionary<string, object?> line, bool stored, string state = "draft")
    {
        var type = ModelRecords.Parse("warehouse", "store-requisition-line", ShippedDefinitions.Payload("model", "warehouse.store-requisition-line").ToJsonString());
        var rules = type.Rules!;
        foreach (var field in type.Fields) line.TryAdd(field.Name, null);
        var lookups = rules.Where(r => r.Lookups.Count > 0).ToDictionary(r => r, r => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>)r.Lookups.Keys
            .ToDictionary(k => k, _ => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["state"] = state }));
        return RecordRules.Broken(rules, line, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Today,
            lookups, stored ? line : null)?.Field;
    }

    [Theory]
    [InlineData(10, null, 0, null)]
    [InlineData(10, 10, 4, null)]
    [InlineData(0, null, 0, "requested-quantity")]
    [InlineData(10, 11, 0, "approved-quantity")]
    [InlineData(10, -1, 0, "approved-quantity")]
    [InlineData(10, 3, 4, "approved-quantity")]   // less than was issued already
    public void A_line_asks_more_than_zero_and_its_approved_quantity_stays_between_the_issued_and_the_requested(int requested, int? approved, int issued, string? refused)
        => Assert.Equal(refused, Refused(new() { ["requested-quantity"] = (decimal)requested, ["approved-quantity"] = (decimal?)approved, ["issued-quantity"] = (decimal)issued }, stored: true));

    [Fact]
    public void A_line_is_added_to_a_draft_only()
    {
        Assert.Null(Refused(new() { ["requested-quantity"] = 5m, ["issued-quantity"] = 0m }, stored: false));
        Assert.Equal("store-requisition", Refused(new() { ["requested-quantity"] = 5m, ["issued-quantity"] = 0m }, stored: false, state: "submitted"));
    }
}
