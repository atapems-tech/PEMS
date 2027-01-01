using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the purchase order and its approval: what each step refuses, the total, the route by the authority rules, and who may approve or return an order.
/// The refusals of the shipped actions are run with values made here.
/// </summary>
public sealed class PurchaseOrderShippedTests
{
    private const string Order = "supply.purchase-order", Line = "supply.po-line";

    private static JsonObject File(string kind, string key)
        => ShippedDefinitions.Members(kind, key);

    private static JsonObject Section(string section, string name) => (JsonObject)File("model", Order)[section]![name]!["payload"]!;
    private static List<JsonObject> Steps(string action) => ((JsonArray)Section("actions", action)["parameters"]!["steps"]!).OfType<JsonObject>().ToList();
    private static JsonObject Step(string action, string name) => Steps(action).Single(s => (string?)s["as"] == name);
    /// <summary>What a values.compute step of a shipped action answers to these values.</summary>
    private static ActionOutcome Run(string action, string step, Dictionary<string, string?> values, string user = "buyer", params string[] roles)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", roles, user, (JsonObject)Step(action, step)["parameters"]!), default).GetAwaiter().GetResult();
    private static string? Refusal(string action, Dictionary<string, string?> values) => Run(action, "c", values).FormError?.Texts["en"];
    private static JsonObject Transition(string slug) => ((JsonArray)File("flow", Order)["transitions"]!).OfType<JsonObject>().Single(t => (string)t["slug"]! == slug);

    private static readonly string[] Actions = ["po-create", "po-create-from-mr", "po-add-lines", "po-update-line", "po-remove-line", "po-submit", "po-route", "po-approve", "po-reject", "po-issue"];

    [Fact]
    public void The_models_keep_the_columns_the_status_words_and_the_numbers_of_their_tables()
    {
        foreach (var (key, name, table) in new[] { (Order, "PurchaseOrder", "PurchaseOrders"), (Line, "PurchaseOrderLine", "PurchaseOrderLines") })
        {
            var adopt = (JsonObject)File("model", key)["storage"]!["adopt"]!;
            Assert.Equal((name, table), ((string)adopt["entity"]!, (string)adopt["table"]!["name"]!));
            var fields = ((JsonArray)File("model", key)["fields"]!).Select(f => (string)f!["slug"]!).ToHashSet();
            Assert.All((JsonObject)adopt["columns"]!, column => Assert.Contains(column.Key, fields));
        }
        // the status column keeps the words the table holds
        var states = (JsonObject)File("model", Order)["storage"]!["adopt"]!["columns"]!["state"]!["values"]!;
        Assert.Equal(["Draft", "Submitted", "Approved", "Issued", "Closed", "Cancelled"], states.Select(s => (string)s.Value!).ToArray());
        Assert.Equal(((JsonArray)File("flow", Order)["statuses"]!).Select(s => (string)s!["slug"]!).ToArray(), states.Select(s => s.Key).ToArray());
        // the number comes from the numbering scheme of the project; one number per project
        var number = ((JsonArray)File("model", Order)["fields"]!).OfType<JsonObject>().Single(f => (string)f["slug"]! == "po-number");
        Assert.Equal(("PurchaseOrder", "project-id"), ((string)number["numberingScheme"]!["type"]!, (string)number["numberingScheme"]!["project"]!));
        Assert.Equal(["project-id", "po-number"], ((JsonArray)File("model", Order)["rules"]!["unique"]![0]!["fields"]!).Select(f => (string)f!).ToArray());
        Assert.Equal(["order"], ((JsonArray)((JsonArray)File("model", Line)["fields"]!).OfType<JsonObject>().Single(f => (string)f["slug"]! == "line-no")["default"]!["next"]!["scope"]!).Select(f => (string)f!).ToArray());
    }

    [Fact]
    public void Each_action_asks_its_right()
        => Assert.Equal(["PurchaseOrder.Create", "PurchaseOrder.Create", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.View",
            "PurchaseOrder.View", "PurchaseOrder.Approve"], Actions.Select(a => (string)Section("actions", a)["permission"]!).ToArray());

    [Theory]
    [InlineData("po-create")]
    [InlineData("po-create-from-mr")]
    public void Each_way_to_make_an_order_needs_the_right_and_records_its_maker_for_the_separation_of_duties(string action)
    {
        Assert.Equal("create", (string)Step(action, "po")["parameters"]!["gate"]!);
        Assert.Equal(("PurchaseOrder", "Create"), ((string)Step(action, "made")["parameters"]!["resource"]!, (string)Step(action, "made")["parameters"]!["action"]!));
    }

    [Fact]
    public void Only_a_requisition_of_the_same_project_that_may_feed_an_order_gives_lines()
    {
        Dictionary<string, string?> Values(string state = "draft", string found = "true", string project = "3")
            => new() { ["state"] = state, ["found"] = found, ["linked"] = null, ["mrProject"] = project, ["poProject"] = "3", ["mrNumber"] = "MR-1", ["mrDescription"] = "Pumps", ["currency"] = "eur" };
        Assert.Null(Refusal("po-add-lines", Values()));
        Assert.Equal("Lines can be changed only while the PO is a draft (current status: submitted).", Refusal("po-add-lines", Values(state: "submitted")));
        Assert.StartsWith("This MR cannot feed a purchase order", Refusal("po-add-lines", Values(found: "false")));
        Assert.Equal("The MR belongs to another project.", Refusal("po-add-lines", Values(project: "4")));
        Assert.StartsWith("This MR cannot feed a purchase order", Refusal("po-create-from-mr", Values(found: "false")));
        Assert.Equal("EUR", Run("po-create-from-mr", "c", Values()).Returned!["currency"]);
    }

    [Theory]
    [InlineData("po-create-from-mr")]
    [InlineData("po-add-lines")]
    public void The_fields_a_line_made_from_a_requisition_writes_are_fields_of_the_line(string action)
    {
        var lines = (JsonObject)Step(action, "lines")["parameters"]!;
        var type = ModelRecords.Parse("supply", "po-line", ShippedDefinitions.Payload("model", Line));
        foreach (var (field, _) in (JsonObject)lines["values"]!) Assert.NotNull(type.Field(field));
        foreach (var (_, field) in (JsonObject)lines["map"]!) Assert.NotNull(type.Field((string)field!));
    }

    /// <summary>SCRUM-1550: the refusal names the model, so the user reads the title of the status.</summary>
    [Fact]
    public async Task A_refusal_shows_the_title_of_the_status()
    {
        await using var provider = new ServiceCollection().AddSingleton<IDefinitionStore>(new StubDefinitionStore([.. new[] { "model", "flow" }
            .SelectMany(kind => ShippedDefinitions.All(kind).Where(d => d.Key == Order)
                .Select(d => new PublishedDefinition(kind, d.Key, "core", 1, d.PayloadJson, "hash")))])).BuildServiceProvider();
        var outcome = await new ValuesComputeStep(scopes: provider.GetRequiredService<IServiceScopeFactory>()).ExecuteAsync(new ActionInvocation(
            new Dictionary<string, string?> { ["state"] = "submitted" }, "en", [], "buyer", (JsonObject)Step("po-remove-line", "c")["parameters"]!), default);
        Assert.Equal("Lines can be changed only while the PO is a draft (current status: Submitted).", outcome.FormError?.Texts["en"]);
        Assert.DoesNotContain("submitted", outcome.FormError?.Texts["fa"]);
    }

    [Fact]
    public void A_line_changes_only_while_the_order_is_a_draft_and_to_a_quantity_and_a_price_that_can_be()
    {
        Dictionary<string, string?> Values(string state = "draft", string? quantity = "2", string? price = "0") => new() { ["state"] = state, ["quantity"] = quantity, ["unitPrice"] = price, ["freeTextReason"] = null };
        Assert.Null(Refusal("po-update-line", Values()));
        Assert.All(new[] { "po-update-line", "po-remove-line" }, a => Assert.Equal("Lines can be changed only while the PO is a draft (current status: issued).", Refusal(a, Values(state: "issued"))));
        Assert.All(new[] { "0", "-1", null }, q => Assert.Equal("The quantity must be greater than zero.", Refusal("po-update-line", Values(quantity: q))));
        Assert.All(new[] { "-0.5", null }, p => Assert.Equal("The unit price cannot be negative.", Refusal("po-update-line", Values(price: p))));
        Assert.Null(Refusal("po-remove-line", Values()));
    }

    [Fact]
    public void The_submit_checks_the_lines_totals_them_and_routes_by_the_lowest_fitting_authority_level()
    {
        Dictionary<string, string?> Values(string state = "draft", string lines = "1", string? currency = " usd ") => new() { ["state"] = state, ["lines"] = lines, ["currency"] = currency };
        Assert.Equal("USD", Run("po-submit", "c", Values()).Returned!["currency"]);
        Assert.StartsWith("Lines can be changed only while the PO is a draft", Refusal("po-submit", Values(state: "submitted")));
        Assert.Equal("A purchase order needs at least one line.", Refusal("po-submit", Values(lines: "0")));
        Assert.Equal("Enter the currency.", Refusal("po-submit", Values(currency: null)));
        // SCRUM-547: a stock line of a catalogue request takes its material, or the submit stops with the line named
        var link = (JsonObject)Step("po-submit", "link")["parameters"]!;
        Assert.Equal("po-stock-material", (string)link["find"]!["source"]!);
        Assert.Equal("found.id", (string)link["set"]!["material-item"]!);
        Assert.StartsWith("Line {= row['line-no']}: the part {= coalesce(row['part-number'], row.description)} has no material record", (string)link["refuse"]![0]!["message"]!["en"]!);
        Assert.True((bool)Section("sources", "po-stock-material")["parameters"]!["where"]!["is-stock-item"]!);
        // the total is the sum over the lines; the rule is the lowest active level of the currency whose range holds it
        var amount = ExpressionCompiler.Compile((string)Step("po-submit", "sum")["parameters"]!["measures"]![0]!["expr"]!, ["row"]);
        Assert.Equal(7.5, amount.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["quantity"] = 3m, ["unit-price"] = 2.5m } }, DateTime.Now)));
        var rule = (JsonObject)Step("po-submit", "rule")["parameters"]!;
        Assert.Equal(("supply.po-authority-rule", "level", true), ((string)rule["model"]!, (string)rule["order"]!, (bool)rule["optional"]!));
        Assert.Equal("param:total", (string)rule["where"]!["min-amount"]!["lte"]!);
        Assert.Equal("param:total", (string)rule["where"]!["$or"]![1]!["max-amount"]!["gte"]!);
        // no rule: the order is submitted and waits (responsible not set); a rule: its role is the participant of the approval task
        var start = Step("po-submit", "task");
        Assert.Equal("steps.rule.found == 'true'", (string)start["when"]!);
        Assert.Equal((ShippedFlows.PurchaseOrderApproval, "step:rule.approver-role"), ((string)start["parameters"]!["flow"]!, (string)start["values"]!["participants"]!));

        var submit = Transition("submit");
        Assert.Equal(("edit", "submitted"), ((string)submit["gate"]!, (string)submit["to"]!));
        Assert.Equal(["A purchase order needs at least one line.", "Enter the currency.", "The quantity must be greater than zero: line {counts.rows}.", "The unit price cannot be negative: line {counts.rows}.",
            "A stock line needs a delivery warehouse: line {counts.rows}.",
            "Only catalogued parts are allowed on purchase orders (setting Procurement__CatalogueOnlyLines): line {counts.rows}.",
            "A line that goes into stock must be a catalogued part; register the part or switch off its Stock line: line {counts.rows}.",
            "A line that is not catalogued needs a commodity group: line {counts.rows}.", "A line that is not catalogued needs a reason: line {counts.rows}."],
            ((JsonArray)submit["guards"]!).Select(g => (string)g!["message"]!["en"]!).ToArray());
        Assert.Equal("supply.procurement-settings", (string)submit["guards"]![5]!["settings"]!);
        Assert.True((bool)File("model", "supply.procurement-settings")["model"]!["singleton"]!);
        var stored = (JsonObject)((JsonArray)submit["effects"]!).OfType<JsonObject>().Single(e => (string)e["kind"]! == "update-records")["set"]!;
        Assert.Equal(["value", "authority-rule", "approver-role", "rejection-reason", "approved-at", "approved-by"], stored.Select(s => s.Key).ToArray());
    }

    [Fact]
    public void Only_the_routed_role_approves_and_never_the_one_who_created_or_submitted_the_order()
    {
        ActionOutcome Approve(string user, string role, string? maker = "buyer", string? sender = "Buyer ", string state = "submitted", string? routed = "ProcurementManager")
            => Run("po-approve", "c", new() { ["state"] = state, ["role"] = routed, ["createdBy"] = maker, ["submittedBy"] = sender }, user, role);
        Assert.True(Approve("manager", "ProcurementManager").Ok);
        Assert.Equal("Only the approver role of this PO's authority level can decide it.", Approve("manager", "Buyer").FormError!.Texts["en"]);
        const string own = "The person who created or submitted the PO cannot approve it (segregation of duties).";
        Assert.Equal(own, Approve("BUYER", "ProcurementManager").FormError!.Texts["en"]);
        Assert.Equal(own, Approve("BUYER", "ProcurementManager", sender: "other").FormError!.Texts["en"]);
        Assert.Equal(own, Approve("BUYER", "ProcurementManager", maker: "other").FormError!.Texts["en"]);
        Assert.Equal("The PO is not waiting for approval (current status: draft).", Approve("manager", "ProcurementManager", state: "draft").FormError!.Texts["en"]);
        Assert.StartsWith("Responsible not set", Approve("manager", "ProcurementManager", routed: null).FormError!.Texts["en"]);
        var asked = Step("po-approve", "c")["values"]!;
        Assert.Equal(("step:po.created-by", "step:po.submitted-by"), ((string)asked["createdBy"]!, (string)asked["submittedBy"]!));
        // the flow says the same to anyone who reaches the step another way
        Assert.Equal("!isEmpty(record['approver-role']) && hasRole(record['approver-role'])", (string)Transition("approve")["condition"]!);
    }

    [Fact]
    public void A_return_is_the_role_s_reject_or_the_buyer_s_take_back_of_an_order_without_a_valid_route()
    {
        Dictionary<string, string?> Routed(string? role, string active = "true") => new() { ["state"] = "submitted", ["role"] = role, ["curFound"] = role is null ? "false" : "true", ["curActive"] = active, ["curRole"] = role };
        Assert.False(Run("po-reject", "ask", new() { ["reason"] = " " }).Ok);
        Assert.Equal("reject", Run("po-reject", "c", Routed("Manager"), "boss", "Manager").Returned!["transition"]);
        Assert.Equal("Only the approver role of this PO's authority level can decide it.", Refusal("po-reject", Routed("Manager")));
        Assert.All(new[] { Routed(null), Routed("Manager", "false") }, route => Assert.Equal("take-back", Run("po-reject", "c", route).Returned!["transition"]));
        Assert.False(Run("po-reject", "c", new(Routed("Manager")) { ["state"] = "approved" }, "boss", "Manager").Ok);
        Assert.Equal("posted.reason", (string)Transition("reject")["effects"]![0]!["value"]!);
        Assert.Equal("edit", (string)Transition("take-back")["gate"]!);
        Assert.Null(Transition("reject")["gate"]);
    }

    [Fact]
    public void Only_a_submitted_order_without_a_valid_route_is_routed_again()
    {
        Dictionary<string, string?> Values(string state, string? role, string active)
            => new() { ["state"] = state, ["role"] = role, ["curFound"] = role is null ? "false" : "true", ["curActive"] = active, ["curRole"] = role, ["currency"] = "usd", ["value"] = "10" };
        Assert.Equal("false", Run("po-route", "c", Values("submitted", null, "")).Returned!["routed"]);
        Assert.Equal("true", Run("po-route", "c", Values("submitted", "Manager", "false")).Returned!["routed"]);   // its rule no longer holds: the old task is ended first
        Assert.Equal("The PO already has an approver.", Refusal("po-route", Values("submitted", "Manager", "true")));
        Assert.False(Run("po-route", "c", Values("draft", null, "")).Ok);
    }

    [Fact]
    public void An_approved_order_is_issued_under_the_strict_access_decision()
    {
        Assert.Equal("access.check", (string)Steps("po-issue")[0]["handler"]!);
        var may = (JsonObject)Step("po-issue", "may")["parameters"]!;
        Assert.Equal(("PurchaseOrder", "Approve", "strict"), ((string)may["resource"]!, (string)may["action"]!, (string)may["mode"]!));
        var issue = Transition("issue");
        Assert.Equal("approve", (string)issue["gate"]!);
        Assert.Equal(2, ((JsonArray)issue["guards"]!).Count);
    }
}
