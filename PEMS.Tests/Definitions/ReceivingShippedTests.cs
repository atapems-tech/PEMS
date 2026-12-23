using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Inventory;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1): receiving against purchase order lines is on definitions: the read-only model warehouse.order-line (no price) with the quantities per line, the over / short / damaged
/// report and the actions of warehouse.irn-line, the inspection release of core.po-line, and the hold task of the receipt's own actions. The quantities are held against
/// <see cref="PoLineSupply"/>, the one rule set they had (net demand still uses it).
/// </summary>
public sealed class ReceivingShippedTests
{
    private static JsonObject Model(string key) => ShippedDefinitions.ContainerPayload("model", key);
    private static JsonObject Parameters(string model, string source) => (JsonObject)Model(model)["sources"]![source]!["payload"]!["parameters"]!;
    private static JsonObject Action(string model, string action) => (JsonObject)Model(model)["actions"]![action]!["payload"]!;
    private static List<JsonObject> Steps(string model, string action) => ((JsonArray)Action(model, action)["parameters"]!["steps"]!).OfType<JsonObject>().ToList();
    private static string[] Refusals(string model, string action) => Steps(model, action)
        .SelectMany(s => ((JsonArray?)s["parameters"]?["refuse"] ?? []).Select(r => (string)r!["message"]!["en"]!).Concat(s["parameters"]?["missing"] is JsonObject m ? [(string)m["en"]!] : [])).ToArray();

    private static readonly (string Model, string Action, string Permission)[] Actions =
    [
        ("warehouse.irn-line", "irn-receive-from-po", "IRN.Create"), ("warehouse.irn-line", "irn-decide-rejection", "PurchaseOrder.Edit"), ("core.po-line", "po-release-inspection", "IRN.Approve"),
        ("warehouse.irn", "irn-approve", "IRN.View"), ("warehouse.irn", "irn-resolve-hold", "IRN.View"),
    ];

    [Fact]
    public void Every_step_and_source_is_accepted_by_the_part_it_names_and_keeps_its_permission()
    {
        var handlers = ShippedKinds.ActionHandlers().GroupBy(h => h.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var (model, action, permission) in Actions)
        {
            Assert.Equal(permission, (string)Action(model, action)["permission"]!);
            Assert.Empty(ShippedKinds.StepsHandler().ValidateParameters((JsonObject)Action(model, action)["parameters"]!).Select(e => $"{action}{e.Pointer}: {e.Message}"));
            foreach (var step in Steps(model, action))
            {
                Assert.NotEqual("operation.invoke", (string)step["handler"]!);
                Assert.Empty(handlers[(string)step["handler"]!].ValidateParameters(step["parameters"] as JsonObject).Select(e => $"{action}/{(string?)step["as"]}{e.Pointer}: {e.Message}"));
            }
        }
        foreach (var (model, source, permission) in new[] { ("warehouse.order-line", "irn-po-lines", "IRN.View"), ("warehouse.order-line", "purchase-order-receiving", "PurchaseOrder.View"), ("warehouse.irn-line", "irn-osd", "IRN.View") })
        {
            Assert.Equal(permission, (string)Model(model)["sources"]![source]!["payload"]!["permission"]!);
            var p = Parameters(model, source);
            var errors = new List<DefinitionFieldError>();
            RecordReadColumns.Check(p, ((JsonArray)p["fields"]!).Select(f => f is JsonObject o ? (string)o["name"]! : (string)f!)
                .Concat(((JsonArray)p["lookups"]!).SelectMany(l => new[] { (string)l!["name"]! }.Concat((l["columns"] as JsonObject ?? []).Select(c => c.Key)))), errors);
            Assert.Empty(errors.Select(e => $"{source}{e.Pointer}: {e.Message}"));
        }
    }

    [Fact]
    public void The_warehouse_sees_an_order_line_without_its_price_and_cannot_write_it()
    {
        var model = Model("warehouse.order-line");
        var adopt = (JsonObject)model["storage"]!["adopt"]!;
        Assert.Null(adopt["write"]);
        Assert.Equal(["read"], ((JsonArray)model["access"]!["everyone"]!).Select(a => (string)a!).ToArray());
        Assert.DoesNotContain("UnitPrice", ((JsonObject)adopt["columns"]!).Select(c => (string)c.Value!));
        foreach (var (_, column) in (JsonObject)adopt["columns"]!) Assert.NotNull(typeof(PurchaseOrderLine).GetProperty((string)column!));
        foreach (var (_, column) in (JsonObject)Model("warehouse.inspection-plan")["storage"]!["adopt"]!["columns"]!) Assert.NotNull(typeof(InspectionTestPlan).GetProperty((string)column!));
        foreach (var (_, column) in (JsonObject)Model("warehouse.irn-line")["storage"]!["adopt"]!["columns"]!) Assert.NotNull(typeof(IrnReceiptLine).GetProperty((string)column!));
    }

    [Fact]
    public void The_refusals_of_receiving_are_the_ones_the_service_gave()
    {
        Assert.Equal(["Not found.", "Lines can only be added while the receipt is in Draft.", "This receipt is not linked to a purchase order.", "Enter a quantity for at least one line.", "Quantities cannot be negative.",
            "Not found.", "The purchase order is not issued.", "The receipt vendor differs from the PO vendor.", "A line does not belong to the PO of this receipt.", "A non-catalogued PO line cannot be received into stock.",
            "A non-catalogued PO line cannot be received into stock."], Refusals("warehouse.irn-line", "irn-receive-from-po"));
        Assert.Equal(["Not found.", "Not found.", "Unknown decision.", "This receipt line is not linked to a PO line.", "The decision is possible after the disposition is approved.", "Nothing was rejected on this line."],
            Refusals("warehouse.irn-line", "irn-decide-rejection"));
        Assert.Equal(["Not found.", "Not found.", "The purchase order is not issued.", "This line is already released for shipment.", "The selected ITP was not found."], Refusals("core.po-line", "po-release-inspection"));
    }

    [Fact]
    public void An_open_hold_starts_the_task_of_the_warehouse_manager_and_the_last_resolved_one_ends_it()
    {
        var approve = Steps("warehouse.irn", "irn-approve");
        Assert.Equal(["workflow.transition", "record.measure", "workflow.start"], approve.Select(s => (string)s["handler"]!).ToArray());
        Assert.Equal("steps.holds.open != '0'", (string)approve[2]["when"]!);
        Assert.Equal(PEMS.Persistence.Workflow.IrnHoldResolutionFlow.BusinessObjectType, (string)approve[2]["parameters"]!["objectType"]!);
        Assert.True(ShippedDefinitions.Exists("workflow", (string)approve[2]["parameters"]!["workflow"]!));
        var where = (JsonObject)approve[1]["parameters"]!["measures"]![0]!["where"]!;
        Assert.Equal("closed", (string)where["irn.state"]!);
        Assert.True(where.ContainsKey("hold-resolved-at") && where["hold-resolved-at"] is null);

        // the role that may resolve a hold is the role as the catalog of roles names it
        var step = ((JsonArray)ShippedDefinitions.ContainerPayload("flow", "warehouse.irn")["transitions"]!).OfType<JsonObject>().Single(t => (string)t["slug"]! == "resolve-hold");
        Assert.Equal([PEMS.Persistence.Identity.RoleCatalog.WarehouseManager, "SystemAdmin"], ((JsonArray)step["roles"]!).Select(r => (string)r!).ToArray());

        // the manager completes the task; who else may resolve a hold is no holder of its stage, so the task is ended without a decision
        var resolve = Steps("warehouse.irn", "irn-resolve-hold");
        Assert.Equal(["workflow.transition", "record.measure", "values.compute", "workflow.execute", "workflow.cancel"], resolve.Select(s => (string)s["handler"]!).ToArray());
        Assert.Contains($"hasRole('{PEMS.Persistence.Identity.RoleCatalog.WarehouseManager}')", (string)resolve[2]["parameters"]!["values"]!["manager"]!);
        Assert.All(resolve.Skip(3), s => Assert.StartsWith("steps.holds.open == '0'", (string)s["when"]!));
        Assert.Equal("skip", (string)resolve[3]["parameters"]!["idle"]!);
    }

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
        var counts = ((JsonArray)p["counts"]!).OfType<JsonObject>().Where(c => (string)c["recordType"]! == "warehouse.irn-line").ToList();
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
                    random.Next(3) switch { 0 => IrnRejectionActions.CloseShort, 1 => IrnRejectionActions.Replace, _ => null });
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

    // ------------------------------------------------------------------ the two words of a count this unit added

    private static RecordType Line() => ModelRecords.Parse("wq", "line", """
        { "model": { "module": "wq", "slug": "line" }, "fields": [ { "slug": "order", "type": "lookup", "target": "wq.order" }, { "slug": "delivery", "type": "number" }, { "slug": "points", "type": "decimal" } ] }
        """);

    [Fact]
    public void A_running_total_sums_the_rows_before_each_row_of_the_same_group()
    {
        var count = JsonNode.Parse("""{ "name": "used", "recordType": "wq.line", "parent": "order", "on": "order", "measure": "running", "field": "points", "where": { "delivery": 7 }, "everyRow": true }""")!.AsObject();
        var sql = RecordReadColumns.CountSql(Line(), count, [3, 5], [], null, []);
        Assert.StartsWith("SELECT [id] AS [k], COALESCE(SUM([points]) OVER (PARTITION BY [order] ORDER BY [id] ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS [v] FROM ", sql);
        Assert.Contains("[order] IN (", sql);
        Assert.DoesNotContain("GROUP BY", sql);

        var types = new Dictionary<string, RecordType> { ["wq.line"] = Line() };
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
        var count = JsonNode.Parse("""{ "name": "big", "recordType": "wq.line", "parent": "id", "on": "order", "where": { "points": { "gt": 3 } }, "everyRow": true }""")!.AsObject();
        var sql = RecordReadColumns.CountSql(Line(), count, [3], [], null, []);
        Assert.StartsWith("SELECT [id] AS [k], COUNT(*) AS [v] FROM ", sql);
        Assert.EndsWith("GROUP BY [id];", sql);
        Assert.Empty(RecordReadColumns.Problems("s", new JsonObject { ["counts"] = new JsonArray(count.DeepClone()) }, Line(), new Dictionary<string, RecordType> { ["wq.line"] = Line() }));
        var errors = new List<DefinitionFieldError>();
        count.Remove("on");
        RecordReadColumns.Check(new JsonObject { ["counts"] = new JsonArray(count.DeepClone()) }, ["order"], errors);
        Assert.Contains(errors, e => e.Pointer == "/counts/0/on");
    }
}
