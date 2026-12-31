using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.Procurement;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: receiving against purchase order lines: what the receipt, the decision on a rejected line and the inspection release refuse, the quantities per line and the over / short report.
/// The quantities are held against <see cref="PoLineSupply"/>, the rule set the net demand uses (the hold task of the receipt: IrnFlowShippedTests).
/// </summary>
public sealed class ReceivingShippedTests
{
    private static JsonObject Model(string key) => ShippedDefinitions.Members("model", key);
    private static JsonObject Parameters(string model, string source) => (JsonObject)Model(model)["sources"]![source]!["payload"]!["parameters"]!;
    private static JsonObject Action(string model, string action) => (JsonObject)Model(model)["actions"]![action]!["payload"]!;
    private static List<JsonObject> Steps(string model, string action) => ((JsonArray)Action(model, action)["parameters"]!["steps"]!).OfType<JsonObject>().ToList();
    /// <summary>What a values.compute step of a shipped action refuses these values with; null when it does not.</summary>
    private static string? Refusal(string model, string action, string step, Dictionary<string, string?> values)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", [], "buyer", (JsonObject)((JsonArray)ShippedSettings.Filled(Action(model, action))["parameters"]!["steps"]!).Single(s => (string?)s!["as"] == step)!["parameters"]!), default)
            .GetAwaiter().GetResult().FormError?.Texts["en"];

    [Theory]
    [InlineData("warehouse.irn-line", "actions", "irn-receive-from-po", "IRN.Create")]
    [InlineData("warehouse.irn-line", "actions", "irn-decide-rejection", "PurchaseOrder.Edit")]
    [InlineData("supply.po-line", "actions", "po-release-inspection", "PurchaseOrder.View")]
    [InlineData("warehouse.order-line", "sources", "irn-po-lines", "IRN.View")]
    [InlineData("warehouse.order-line", "sources", "purchase-order-receiving", "PurchaseOrder.View")]
    [InlineData("warehouse.irn-line", "sources", "irn-osd", "IRN.View")]
    public void Each_action_and_source_asks_its_right(string model, string section, string name, string permission)
        => Assert.Equal(permission, (string)Model(model)[section]![name]!["payload"]!["permission"]!);

    [Fact]
    public void The_warehouse_sees_an_order_line_without_its_price_and_cannot_write_it()
    {
        var model = Model("warehouse.order-line");
        var adopt = (JsonObject)model["storage"]!["adopt"]!;
        Assert.Null(adopt["write"]);
        Assert.Equal(["read"], ((JsonArray)model["access"]!["everyone"]!).Select(a => (string)a!).ToArray());
        Assert.DoesNotContain("UnitPrice", ((JsonObject)adopt["columns"]!).Select(c => (string)c.Value!));
    }

    [Theory]
    [InlineData("head", "state=draft;order=5;quantity=2", null)]
    [InlineData("head", "state=submitted;order=5;quantity=2", "Lines can only be added while the receipt is in Draft (current status: Submitted).")]
    [InlineData("head", "state=draft;order=;quantity=2", "This receipt is not linked to a purchase order.")]
    [InlineData("head", "state=draft;order=5;quantity=0", "Enter a quantity for at least one line.")]
    [InlineData("head", "state=draft;order=5;quantity=-1", "Quantities cannot be negative.")]
    [InlineData("order", "status=Issued;orderVendor=7;vendor=7", null)]
    [InlineData("order", "status=Approved;orderVendor=7;vendor=7", "The purchase order is not issued (current status: Approved).")]
    [InlineData("order", "status=Issued;orderVendor=7;vendor=8", "The receipt vendor differs from the PO vendor.")]
    [InlineData("item", "material=9", null)]
    [InlineData("item", "material=", "A non-catalogued PO line cannot be received into stock.")]
    public void A_line_is_received_on_a_draft_receipt_of_an_issued_order_of_its_vendor(string step, string values, string? refusal)
        => Assert.Equal(refusal, Refusal("warehouse.irn-line", "irn-receive-from-po", step, Values(values)));

    [Theory]
    [InlineData("decision=Replace;orderLine=4;state=closed;rejected=1;held=", null)]
    [InlineData("decision=CloseShort;orderLine=4;state=closed;rejected=;held=2", null)]
    [InlineData("decision=Keep;orderLine=4;state=closed;rejected=1;held=", "Unknown decision.")]
    [InlineData("decision=Replace;orderLine=;state=closed;rejected=1;held=", "This receipt line is not linked to a PO line.")]
    [InlineData("decision=Replace;orderLine=4;state=draft;rejected=1;held=", "The decision is possible after the disposition is approved (current status: Draft).")]
    [InlineData("decision=Replace;orderLine=4;state=closed;rejected=0;held=", "Nothing was rejected on this line.")]
    public void Only_a_rejected_quantity_of_a_closed_receipt_is_decided(string values, string? refusal)
        => Assert.Equal(refusal, Refusal("warehouse.irn-line", "irn-decide-rejection", "c", Values(values)));

    [Theory]
    [InlineData("status=Issued;released=", null)]
    [InlineData("status=Draft;released=", "The purchase order is not issued (current status: Draft).")]
    [InlineData("status=Issued;released=2026-12-01", "This line is already released for shipment (at 2026-12-01).")]
    public void A_line_of_an_issued_order_is_released_for_shipment_once(string values, string? refusal)
        => Assert.Equal(refusal, Refusal("supply.po-line", "po-release-inspection", "c", Values(values)));

    private static Dictionary<string, string?> Values(string text)
        => text.Split(';').Select(v => v.Split('=')).ToDictionary(v => v[0], v => v[1].Length == 0 ? null : v[1]);

    // ------------------------------------------------------------------ the quantities, against PoLineSupply

    /// <summary>The value of a count of a source over the receipt lines <paramref name="lines"/>: its where (state of the receipt, open hold) and its field or expression, as the database works them out.</summary>
    private static decimal Total(JsonObject count, IEnumerable<PoLineReceipt> lines)
    {
        var states = count["where"]!["irn.state"] is JsonObject many ? ((JsonArray)many["in"]!).Select(s => (string)s!).ToArray() : [(string)count["where"]!["irn.state"]!];
        var openOnly = ((JsonObject)count["where"]!).ContainsKey("hold-resolved-at");
        var source = (string?)count["expr"] ?? $"coalesce(row['{(string)count["field"]!}'], 0)";
        return lines.Where(l => states.Contains(l.IrnStatus switch { "PendingApproval" => "pending-approval", var s => s.ToLowerInvariant() }) && !(openOnly && l.HoldResolved)).Sum(l =>
            Convert.ToDecimal(ExpressionCompiler.Compile(source, ["row"]).Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = Row(l) }, DateTime.Now)), CultureInfo.InvariantCulture));
    }

    private static Dictionary<string, object?> Row(PoLineReceipt l) => new()
    {
        ["received-quantity"] = l.Received, ["accepted-quantity"] = l.Accepted, ["rejected-quantity"] = l.Rejected, ["hold-quantity"] = l.Hold, ["hold-accepted-quantity"] = l.HoldAccepted,
        ["hold-rejected-quantity"] = l.HoldRejected, ["hold-resolved-at"] = l.HoldResolved ? new DateTime(2026, 12, 1) : null, ["rejection-action"] = l.RejectionAction,
    };

    private static decimal Number(object? value) => Convert.ToDecimal(value, CultureInfo.InvariantCulture);

    [Fact]
    public void The_quantities_of_an_order_line_are_those_of_the_one_rule_set()
    {
        var p = Parameters("warehouse.order-line", "irn-po-lines");
        Assert.Equal(p["counts"]!.ToJsonString(), Parameters("warehouse.order-line", "purchase-order-receiving")["counts"]!.ToJsonString());
        var counts = ((JsonArray)p["counts"]!).OfType<JsonObject>().Where(c => (string)c["model"]! == "warehouse.irn-line").ToList();
        var random = new Random(7);
        string[] states = ["Draft", "Submitted", "PendingApproval", "Closed", "Cancelled"];
        for (var round = 0; round < 200; round++)
        {
            decimal ordered = random.Next(1, 30);
            var lines = Enumerable.Range(0, random.Next(0, 5)).Select(_ =>
            {
                decimal received = random.Next(1, 15), accepted = random.Next(0, (int)received + 1), hold = random.Next(0, (int)(received - accepted) + 1), heldBack = random.Next(0, (int)hold + 1);
                var state = states[random.Next(states.Length)];
                var closed = state == "Closed"; var resolved = closed && hold > 0 && random.Next(2) == 0;
                return new PoLineReceipt(state, 1, received, closed ? accepted : null, closed ? received - accepted - hold : null, closed ? hold : null, resolved ? hold - heldBack : null, resolved ? heldBack : null, resolved,
                    random.Next(3) switch { 0 => "CloseShort", 1 => "Replace", _ => null });
            }).ToList();
            var expected = PoLineSupply.Compute(ordered, lines);
            var row = new Dictionary<string, object?> { ["id"] = 1, ["quantity"] = ordered, ["inspectedTenders"] = 0, ["material-item"] = 5, ["inspection-released-at"] = null };
            foreach (var count in counts) row[(string)count["name"]!] = Total(count, lines);
            RecordReadColumns.FillComputed([row], (JsonArray)p["computed"]!.DeepClone(), new Dictionary<string, object?>(), [], DateTime.Now);
            Assert.Equal((expected.Received, expected.InQc, expected.Accepted, expected.OnHold, expected.RejectedReplaced, expected.Outstanding, expected.OverReceived),
                (Number(row["received"]), Number(row["inQc"]), Number(row["accepted"]), Number(row["onHold"]), Number(row["replaced"]), Number(row["outstanding"]), Number(row["overReceived"])));
        }
    }

    [Theory]
    // ordered, received before, replaced before, used by earlier lines of this receipt, received now -> over, short (the cases of the report before this receipt)
    [InlineData(20, 0, 0, 0, 12, 0, 8)]
    [InlineData(20, 12, 0, 0, 10, 2, 0)]
    [InlineData(20, 12, 1, 0, 9, 0, 0)]
    [InlineData(20, 0, 0, 15, 8, 3, 0)]
    [InlineData(10, 14, 0, 0, 3, 3, 0)]
    [InlineData(10, 14, 0, 2, 3, 3, 0)]
    public void The_report_measures_over_and_short_against_what_was_open_before_the_line(int ordered, int before, int replaced, int used, int now, int over, int shortage)
    {
        var row = new Dictionary<string, object?>
        {
            ["id"] = 1, ["order-line"] = 4, ["orderQuantity"] = (decimal)ordered, ["receivedBefore"] = (decimal)before, ["replacedBefore"] = (decimal)replaced, ["earlierOnThisReceipt"] = (decimal)used,
            ["received-quantity"] = (decimal)now, ["accepted-quantity"] = null, ["rejected-quantity"] = null, ["hold-quantity"] = null, ["hold-accepted-quantity"] = null, ["hold-rejected-quantity"] = null, ["hold-resolved-at"] = null,
        };
        var free = new Dictionary<string, object?>(row) { ["order-line"] = null, ["orderQuantity"] = null, ["receivedBefore"] = 0m, ["replacedBefore"] = 0m, ["earlierOnThisReceipt"] = 0m };
        RecordReadColumns.FillComputed([row, free], (JsonArray)Parameters("warehouse.irn-line", "irn-osd")["computed"]!.DeepClone(), new Dictionary<string, object?>(), [], DateTime.Now);
        Assert.Equal((over, shortage), ((int)Number(row["over"]), (int)Number(row["short"])));
        Assert.Null(row["accepted"]);
        Assert.Equal((0, 0, 0), ((int)Number(free["ordered"]), (int)Number(free["over"]), (int)Number(free["short"])));   // a line without an order line is neither over nor short
    }

    // ------------------------------------------------------------------ the two words of a count: running and everyRow

    private static RecordModel Line() => ModelRecords.Parse("wq", "line", """
        { "model": { "module": "wq", "slug": "line" }, "fields": [ { "slug": "order", "type": "lookup", "target": "wq.order" }, { "slug": "delivery", "type": "number" }, { "slug": "points", "type": "decimal" } ] }
        """);

    [Fact]
    public void A_running_total_sums_the_rows_before_each_row_of_the_same_group()
    {
        var count = JsonNode.Parse("""{ "name": "used", "model": "wq.line", "parent": "order", "on": "order", "measure": "running", "field": "points", "where": { "delivery": 7 }, "everyRow": true }""")!.AsObject();
        var sql = RecordReadColumns.CountSql(Line(), count, [3, 5], [], null, []);
        Assert.StartsWith("SELECT [id] AS [k], COALESCE(SUM([points]) OVER (PARTITION BY [order] ORDER BY [id] ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS [v] FROM ", sql);
        Assert.Contains("[order] IN (", sql);
        Assert.DoesNotContain("GROUP BY", sql);

        var types = new Dictionary<string, RecordModel> { ["wq.line"] = Line() };
        var parameters = new JsonObject { ["counts"] = new JsonArray(count.DeepClone()) };
        Assert.Empty(RecordReadColumns.Problems("s", parameters, Line(), types));
        var other = ModelRecords.Parse("wq", "order", """{ "model": { "module": "wq", "slug": "order" }, "fields": [ { "slug": "order", "type": "number" } ] }""");
        Assert.Contains(RecordReadColumns.Problems("s", parameters, other, types), p => p.Contains("the rows of the source itself", StringComparison.Ordinal));

        var errors = new List<DefinitionFieldError>();
        count.Remove("on");
        RecordReadColumns.Check(new JsonObject { ["counts"] = new JsonArray(count.DeepClone()) }, ["order"], errors);
        Assert.Contains(errors, e => e.Pointer == "/counts/0/on");
    }

    [Fact]
    public void Parent_id_counts_the_row_a_field_points_to()
    {
        var count = JsonNode.Parse("""{ "name": "big", "model": "wq.line", "parent": "id", "on": "order", "where": { "points": { "gt": 3 } }, "everyRow": true }""")!.AsObject();
        var sql = RecordReadColumns.CountSql(Line(), count, [3], [], null, []);
        Assert.StartsWith("SELECT [id] AS [k], COUNT(*) AS [v] FROM ", sql);
        Assert.EndsWith("GROUP BY [id];", sql);
        Assert.Empty(RecordReadColumns.Problems("s", new JsonObject { ["counts"] = new JsonArray(count.DeepClone()) }, Line(), new Dictionary<string, RecordModel> { ["wq.line"] = Line() }));
        var errors = new List<DefinitionFieldError>();
        count.Remove("on");
        RecordReadColumns.Check(new JsonObject { ["counts"] = new JsonArray(count.DeepClone()) }, ["order"], errors);
        Assert.Contains(errors, e => e.Pointer == "/counts/0/on");
    }
}
