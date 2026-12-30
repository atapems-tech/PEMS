using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the life of an incoming receipt: who takes each step, what a step refuses, how a disposition splits the received quantity, and what an
/// approval and a resolved hold post to the stock. No database: what a step does against one is the engines' own tests.
/// </summary>
public sealed class IrnFlowShippedTests
{
    private static JsonObject Flow => ShippedDefinitions.Load("flow", "warehouse.irn")["payload"]!.AsObject();

    private static Dictionary<string, JsonObject> Transitions => Flow["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    private static string[] Kinds(JsonObject transition) => transition["effects"]!.AsArray().Select(e => e!["kind"]!.GetValue<string>()).ToArray();

    [Fact]
    public void The_statuses_are_stored_under_the_names_the_table_already_holds()
    {
        var type = ModelRecords.Parse("warehouse", "irn", ShippedDefinitions.Payload("model", "warehouse.irn").ToJsonString());
        Assert.Equal("status", type.Field("state")!.Type);
        var values = ShippedDefinitions.Payload("model", "warehouse.irn")["adopt"]!["columns"]!["state"]!;
        Assert.Equal("Status", values["column"]!.GetValue<string>());
        Assert.Equal(new[] { "Draft", "Submitted", "PendingApproval", "Closed", "Cancelled" }, values["values"]!.AsObject().Select(v => v.Value!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void Each_step_asks_its_own_permission_and_the_QA_and_hold_steps_their_roles()
    {
        var gates = ShippedDefinitions.Payload("model", "warehouse.irn")["gates"]!.AsObject();
        var asked = new Dictionary<string, (string Gate, string Permission)>
        {
            ["submit"] = ("submit", "IRN.Create"), ["cancel"] = ("cancel", "IRN.Create"), ["disposition-line"] = ("disposition", "IRN.Edit"), ["disposition-given"] = ("disposition", "IRN.Edit"), ["disposition"] = ("disposition", "IRN.Edit"),
            ["disposition-recorded"] = ("disposition", "IRN.Edit"), ["approve"] = ("approve", "IRN.Approve"), ["reject"] = ("approve", "IRN.Approve"), ["resolve-hold"] = ("resolve-hold", "IRN.Edit"),
        };
        foreach (var (slug, step) in Transitions)
        {
            Assert.Equal(asked[slug].Gate, step["gate"]!.GetValue<string>());
            Assert.Equal(asked[slug].Permission, gates[asked[slug].Gate]!["permission"]!.GetValue<string>());
        }
        string[] Roles(string slug) => Transitions[slug]["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "SystemAdmin", "QAManager" }, Roles("approve"));
        Assert.Equal(new[] { "SystemAdmin", "QAManager" }, Roles("reject"));
        Assert.Equal(new[] { BaseRoles.WarehouseManager, SystemRoles.SystemAdmin }, Roles("resolve-hold"));
    }

    [Fact]
    public void Submit_needs_a_received_line_and_a_disposition_needs_every_line()
    {
        var t = Transitions;
        Assert.Equal("counts.received == 0", t["submit"]["guards"]![0]!["when"]!.GetValue<string>());
        Assert.Equal(0, t["submit"]["guards"]![0]!["counts"]!["received"]!["where"]!["received-quantity"]!["gt"]!.GetValue<int>());
        Assert.Equal(new[] { "counts.lines == 0", "counts.inactive > 0" }, t["disposition"]["guards"]!.AsArray().Select(g => g!["when"]!.GetValue<string>()).ToArray());
        Assert.Equal(new[] { "counts.lines == 0", "counts.unset > 0" }, t["disposition-recorded"]["guards"]!.AsArray().Select(g => g!["when"]!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void A_disposition_by_mode_writes_the_received_quantity_into_one_of_the_three_and_a_pending_record()
    {
        var d = Transitions["disposition"];
        Assert.Equal(new[] { "update-records", "create-record", "create-record" }, Kinds(d));
        var set = d["effects"]![0]!["set"]!;
        Assert.Equal("posted.mode == 'AcceptAll' ? row['received-quantity'] : 0", set["accepted-quantity"]!.GetValue<string>());
        Assert.Equal("posted.mode == 'RejectAll' ? row['received-quantity'] : 0", set["rejected-quantity"]!.GetValue<string>());
        Assert.Equal("posted.mode == 'HoldAll' ? row['received-quantity'] : 0", set["hold-quantity"]!.GetValue<string>());
        Assert.Equal("warehouse.irn-disposition", d["effects"]![1]!["model"]!.GetValue<string>());
        Assert.Equal("'Pending'", d["effects"]![1]!["values"]!["workflow-outcome"]!.GetValue<string>());
    }

    /// <summary>SCRUM-1385: the quantities of every line may come in the form that sends the disposition; a line that is not named gets zeros, which the rule of the line refuses.</summary>
    [Theory]
    [InlineData(4, 10d, 0d, 0d)]
    [InlineData(14, 1.5, 2d, 3d)]
    [InlineData(5, 0d, 0d, 0d)]
    public void The_quantities_of_the_lines_are_read_from_one_text(int line, double accepted, double rejected, double hold)
    {
        var roots = new Dictionary<string, object?> { ["posted"] = new Dictionary<string, object?> { ["lines"] = "14:1.5:2:3; 4:10:0:0;" }, ["row"] = new Dictionary<string, object?> { ["id"] = line } };
        var set = Transitions["disposition-given"]["effects"]![0]!["set"]!.AsObject();
        double Of(string field) => Convert.ToDouble(ExpressionCompiler.Compile((string)set[field]!, ["posted", "row"]).Evaluate(new ExpressionContext(roots, DateTime.Today)));
        Assert.Equal((accepted, rejected, hold), (Of("accepted-quantity"), Of("rejected-quantity"), Of("hold-quantity")));
        var refuse = (string)ShippedDefinitions.Payload("action", "irn-disposition-lines")["parameters"]!["steps"]![0]!["parameters"]!["refuse"]![0]!["when"]!;
        bool Refused(string text) => ExpressionCompiler.Compile(refuse, ["values"]).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["lines"] = text } }, DateTime.Today));
        Assert.False(Refused("14:1.5:2:3; 4:10:0:0;"));
        Assert.True(Refused("14:1.5:2"));
    }

    [Fact]
    public void A_recorded_disposition_is_accepted_before_rejected_before_held_when_all_lines_agree()
    {
        var effects = Transitions["disposition-recorded"]["effects"]!.AsArray();
        Assert.Equal("'PartiallyAccepted'", effects[0]!["values"]!["overall-result"]!.GetValue<string>());
        // the later one wins: Accepted before Rejected before Hold
        Assert.Equal(new[] { "'Hold'", "'Rejected'", "'Accepted'" }, effects.Skip(1).Take(3).Select(e => e!["set"]!["overall-result"]!.GetValue<string>()).ToArray());
        Assert.All(effects.Skip(1).Take(3), e => Assert.Equal("warehouse.irn-line", e!["where"]!["notExists"]!["model"]!.GetValue<string>()));
    }

    [Fact]
    public void An_approval_posts_only_the_accepted_quantity_to_the_stock_row_of_the_line_and_closes_the_record()
    {
        var approve = Transitions["approve"];
        Assert.Equal(new[] { "post", "update-records", "create-record" }, Kinds(approve));
        var post = approve["effects"]![0]!["post"]!;
        Assert.Equal(0, post["each"]!["where"]!["accepted-quantity"]!["gt"]!.GetValue<int>());
        var leg = Assert.Single(post["legs"]!.AsArray())!;
        Assert.Equal("warehouse.stock", leg["balance"]!.GetValue<string>());
        Assert.Equal(new[] { "material-item", "warehouse", "storage-location" }, leg["key"]!.AsObject().Select(k => k.Key).ToArray());
        Assert.True(leg["create"]!.GetValue<bool>());
        Assert.Equal("line['accepted-quantity']", leg["add"]!["on-hand-quantity"]!.GetValue<string>());
        Assert.Equal("'Acceptance'", leg["ledger"]!["values"]!["transaction-type"]!.GetValue<string>());
        Assert.Equal("'IrnReceipt'", leg["ledger"]!["values"]!["reference-type"]!.GetValue<string>());
        Assert.Equal("'Approved'", approve["effects"]![1]!["set"]!["workflow-outcome"]!.GetValue<string>());
        // a rejection posts nothing and clears the three quantities
        var reject = Transitions["reject"];
        Assert.Equal(new[] { "update-records", "update-records", "create-record" }, Kinds(reject));
        Assert.All(reject["effects"]![0]!["set"]!.AsObject(), s => Assert.Equal("null", s.Value!.GetValue<string>()));
    }

    [Fact]
    public void A_hold_resolution_posts_the_accepted_part_of_one_line_and_refuses_a_closed_hold_or_a_wrong_split()
    {
        var resolve = Transitions["resolve-hold"];
        Assert.Equal(new[] { "post", "update-records", "create-record" }, Kinds(resolve));
        Assert.False(resolve["inbox"]!.GetValue<bool>());
        var leg = Assert.Single(resolve["effects"]![0]!["post"]!["legs"]!.AsArray())!;
        Assert.Equal("line.id == number(posted.line)", leg["when"]!.GetValue<string>());
        Assert.Equal(2, leg["refuse"]!.AsArray().Count);
        Assert.Equal("param:line", resolve["effects"]![1]!["match"]!["id"]!.GetValue<string>());
        Assert.Equal("now()", resolve["effects"]![1]!["set"]!["hold-resolved-at"]!.GetValue<string>());
    }

    [Fact]
    public void An_open_hold_starts_the_task_of_the_warehouse_manager_and_the_last_resolved_hold_completes_it()
    {
        static JsonObject[] Steps(string action) => ShippedDefinitions.Load("action", action)["payload"]!["parameters"]!["steps"]!.AsArray().Select(s => s!.AsObject()).ToArray();
        static bool Runs(JsonObject step, string open) => StepsAction.Runs(step["when"]!.GetValue<string>(), new Dictionary<string, string?>(), new Dictionary<string, string?> { ["holds.open"] = open });
        foreach (var (action, last) in new[] { ("irn-approve", "workflow.start"), ("irn-resolve-hold", "workflow.transition") })
        {
            var steps = Steps(action);
            Assert.Equal(new[] { "workflow.transition", "record.measure", last }, steps.Select(s => s["handler"]!.GetValue<string>()));
            var where = steps[1]["parameters"]!["measures"]![0]!["where"]!;
            Assert.Equal((0, true, true), (where["hold-quantity"]!["gt"]!.GetValue<int>(), where["hold-resolved-at"]!["null"]!.GetValue<bool>(), where["is-active"]!.GetValue<bool>()));
            Assert.Equal(ShippedFlows.IrnHoldResolution, steps[2]["parameters"]!["flow"]!.GetValue<string>());
        }
        var (start, done) = (Steps("irn-approve")[2], Steps("irn-resolve-hold")[2]);
        Assert.Equal((true, false), (Runs(start, "2"), Runs(start, "0")));
        Assert.Equal((false, true), (Runs(done, "1"), Runs(done, "0")));
        Assert.Equal(("skip", "skip", "literal:Complete"), (done["parameters"]!["idle"]!.GetValue<string>(), done["parameters"]!["unavailable"]!.GetValue<string>(), done["values"]!["actionType"]!.GetValue<string>()));
    }

    [Fact]
    public void Every_step_that_moves_or_resolves_writes_its_history_row()
    {
        foreach (var (slug, step) in Transitions.Where(t => t.Key is not ("disposition-line" or "disposition-given")))
        {
            var history = step["effects"]!.AsArray().Last()!;
            Assert.True(history["model"]!.GetValue<string>() == "warehouse.irn-history", slug);
            Assert.Equal("step.fromValue", history["values"]!["from-status"]!.GetValue<string>());
            Assert.Equal("step.toValue", history["values"]!["to-status"]!.GetValue<string>());
        }
    }

    /// <summary>The field of the first rule that refuses the line, or null; <paramref name="stored"/>: an edit; <paramref name="state"/>: the status of the receipt it is added to.</summary>
    private static string? Refused(Dictionary<string, object?> line, bool stored, string state = "draft")
    {
        var type = ModelRecords.Parse("warehouse", "irn-line", ShippedDefinitions.Payload("model", "warehouse.irn-line").ToJsonString());
        var rules = type.Rules!;
        foreach (var field in type.Fields) line.TryAdd(field.Name, null);
        var lookups = rules.Where(r => r.Lookups.Count > 0).ToDictionary(r => r, r => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>)r.Lookups.Keys
            .ToDictionary(k => k, _ => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["state"] = state }));
        return RecordRules.Broken(rules, line, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Today,
            lookups, stored ? line : null)?.Field;
    }

    [Theory]
    [InlineData(10, 10, 0, 0, null)]
    [InlineData(10, 4, 3, 3, null)]
    [InlineData(10, null, null, null, null)]                    // no disposition yet
    [InlineData(10, 4, 3, 2, "accepted-quantity")]              // one is missing
    [InlineData(10, 11, -1, 0, "accepted-quantity")]            // the sum is right, a part is negative
    [InlineData(0, 0, 0, 0, "received-quantity")]
    public void The_line_refuses_a_negative_quantity_and_a_split_that_is_not_the_received_quantity(int received, int? accepted, int? rejected, int? hold, string? refused)
        => Assert.Equal(refused, Refused(new() { ["received-quantity"] = (decimal)received, ["accepted-quantity"] = (decimal?)accepted, ["rejected-quantity"] = (decimal?)rejected, ["hold-quantity"] = (decimal?)hold }, stored: true));

    [Fact]
    public void A_line_is_added_to_a_draft_only()
    {
        Assert.Null(Refused(new() { ["received-quantity"] = 5m, ["irn"] = 1 }, stored: false));
        Assert.Equal("irn", Refused(new() { ["received-quantity"] = 5m, ["irn"] = 1 }, stored: false, state: "submitted"));
    }
}
