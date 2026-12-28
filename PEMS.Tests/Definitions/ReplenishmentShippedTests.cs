using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.Definitions.RecordSetsTests;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1066: the replenishment calculation is the shipped action replenishment-run of the model warehouse.replenishment, in place of the net demand, usable stock and recommendation services.
/// The rules of their tests on the SHIPPED definition: the demand, stock, incoming and planned quantities, what makes a result not definitive, and the case each result takes. Pure: the rows of the
/// tables are given (the writes against SQL Server are not covered here).
/// </summary>
public sealed class ReplenishmentShippedTests
{
    private static JsonObject Run() => (JsonObject)ShippedDefinitions.Payload("action", "replenishment-run")["parameters"]!;

    /// <summary>One material (1, unit 1) in one warehouse (1): approved requisition line of 8, stock 3.</summary>
    private static Dictionary<string, Dictionary<string, object?>[]> World(string state = "approved", int asked = 8, int? held = 3) => new()
    {
        ["requisitions"] = [Row(("id", 1), ("state", state), ("warehouse", 1), ("workOrder", null))],
        ["requisitionLines"] = [Line(1, 1, asked)],
        ["materials"] = [Row(("id", 1), ("code", "M-1"), ("uom", 1), ("active", true), ("stockItem", true))],
        ["sites"] = [Row(("id", 1), ("code", "WH-1"), ("active", true))],
        ["stockRows"] = held is { } h ? [Stock(h)] : [],
        ["units"] = [Row(("id", 1), ("code", "EA"), ("name", "Each"))],
    };

    private static Dictionary<string, object?> Line(int id, int requisition, int asked, int issued = 0)
        => Row(("id", id), ("requisition", requisition), ("item", 1), ("requested", asked), ("approved", asked), ("issued", issued), ("uom", null), ("workOrderLine", null));

    private static Dictionary<string, object?> Stock(int onHand, int reserved = 0, int? location = null)
        => Row(("item", 1), ("warehouse", 1), ("location", location), ("active", true), ("onHand", onHand), ("reserved", reserved), ("reorder", null), ("updated", new DateTime(2026, 12, 1)));

    private static void Order(Dictionary<string, Dictionary<string, object?>[]> world, int quantity, string? unit = "ea", int? warehouse = 1)
    {
        world["orders"] = [Row(("id", 1), ("status", "Issued"), ("active", true))];
        world["orderLines"] = [Row(("id", 1), ("order", 1), ("requestItem", null), ("item", 1), ("warehouse", warehouse), ("quantity", quantity), ("unit", unit), ("stockLine", true))];
    }

    private static async Task<IReadOnlyList<Dictionary<string, object?>>> ResultAsync(Dictionary<string, Dictionary<string, object?>[]> world) => (await RunAsync((JsonObject)Run()["sets"]!, world))["result"];

    private static string Text(Dictionary<string, object?> row, string column) => RecordSets.TextOf(row[column]);

    /// <summary>The position and the counters of the case a result takes.</summary>
    private static (int Index, string Counts, string? Write) Case(Dictionary<string, object?> row, Dictionary<string, object?>? current = null)
    {
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["row"] = row, ["current"] = current, ["posted"] = new Dictionary<string, object?>(), ["user"] = new Dictionary<string, object?>(), ["sets"] = new Dictionary<string, object?>(),
            ["counts"] = new Dictionary<string, object?>(), ["notes"] = "", ["run"] = new Dictionary<string, object?> { ["id"] = 1m },
        };
        var cases = ((JsonArray)Run()["cases"]!).Cast<JsonObject>().ToList();
        var index = cases.FindIndex(c => c["when"] is null || ExpressionCompiler.Compile((string)c["when"]!, roots.Keys.ToList()).EvaluateCondition(new ExpressionContext(roots, DateTime.Now)));
        var counts = cases[index]["count"] is JsonArray many ? string.Join(",", many.Select(m => (string)m!)) : (string?)cases[index]["count"] ?? "";
        return (index, counts, (string?)cases[index]["write"]);
    }

    private static Dictionary<string, object?> Current(string state, object? fingerprint, decimal? dismissed = null)
        => new() { ["id"] = 5m, ["state"] = state, ["is-definitive"] = true, ["input-fingerprint"] = fingerprint, ["revision"] = 1m, ["dismissed-shortage"] = dismissed };

    [Fact]
    public void The_shipped_definitions_are_valid_and_the_old_operations_are_gone()
    {
        Assert.Empty(new RecordMergeAction(null!).ValidateParameters(Run()));
        foreach (var key in new[] { "replenishment-run", "replenishment-dismiss", "replenishment-reopen" })
            Assert.NotEqual("operation.invoke", (string)ShippedDefinitions.Payload("action", key)["handler"]!);
        var dismiss = (JsonObject)ShippedDefinitions.Payload("action", "replenishment-dismiss")["parameters"]!["steps"]![0]!["parameters"]!;
        Assert.Empty(new RecordMergeAction(null!).ValidateParameters(dismiss));
        foreach (var key in new[] { "list", "last-run", "notes-attribution", "notes-other", "detail", "sources", "history" })
        {
            var source = ShippedDefinitions.Payload("data-source", "replenishment-" + key);
            Assert.Equal("record-sets", (string)source["provider"]!);
            Assert.Equal("ReplenishmentRecommendation.View", (string)source["permission"]!);
        }
    }

    [Fact]
    public void The_pages_ship_switched_off_and_the_warehouse_manager_alone_runs_and_decides()
    {
        Assert.False((bool)ShippedDefinitions.ContainerPayload("module", "replenishment")["module"]!["enabled"]!);
        var module = new PublishedDefinition("module", "replenishment", "core", 1, ShippedDefinitions.Payload("module", "replenishment").ToJsonString(), "h");
        Assert.Equal(new[] { "replenishment" }, ModuleSwitch.DisabledOf([module], _ => null));
        Assert.Empty(ModuleSwitch.DisabledOf([module], name => name == "Features:ReplenishmentRecommendations:Enabled" ? "true" : null));   // an installation that had it on keeps it on
        var asked = ShippedDefinitions.Rights("warehouse-access").Select(r => (r.Key, Rights: r.Where(p => p.StartsWith("ReplenishmentRecommendation.")).Order().ToArray())).Where(r => r.Rights.Length > 0);
        var (role, rights) = Assert.Single(asked);
        Assert.Equal("WH.Manager", role);
        Assert.Equal(["ReplenishmentRecommendation.Create", "ReplenishmentRecommendation.Edit", "ReplenishmentRecommendation.View"], rights);
        Assert.Equal("ReplenishmentRecommendation.Create", (string)ShippedDefinitions.Payload("action", "replenishment-run")["permission"]!);
        Assert.Equal("ReplenishmentRecommendation.Edit", (string)ShippedDefinitions.Payload("action", "replenishment-dismiss")["permission"]!);
        Assert.Equal("ReplenishmentRecommendation.Edit", (string)ShippedDefinitions.Payload("action", "replenishment-reopen")["permission"]!);
    }

    [Fact]
    public async Task Demand_above_the_usable_stock_is_a_new_recommendation()
    {
        var row = Assert.Single(await ResultAsync(World()));

        Assert.Equal(("8", "0", "8", "3", "5", ""), (Text(row, "gross"), Text(row, "covered"), Text(row, "unreserved"), Text(row, "usable"), Text(row, "shortage"), Text(row, "blocking")));
        Assert.Equal("S:1", Text(row, "sourceKeys"));
        Assert.Equal((64, "evaluated,created", "create"), (Text(row, "fingerprint").Length, Case(row).Counts, Case(row).Write));
        Assert.Equal("M-1 (I1) @ WH-1 (W1)", row["label"]);
    }

    [Fact]
    public async Task A_reservation_covers_its_line_and_is_not_usable_stock()
    {
        var world = World();
        world["stockRows"] = [Stock(3, reserved: 2)];
        world["reservations"] = [Row(("requisition", 1), ("line", 1), ("item", 1), ("quantity", 2), ("issued", 0))];

        var row = Assert.Single(await ResultAsync(world));

        Assert.Equal(("2", "6", "1", "5"), (Text(row, "covered"), Text(row, "unreserved"), Text(row, "usable"), Text(row, "shortage")));
    }

    [Fact]
    public async Task A_submitted_requisition_is_a_notice_and_no_demand()
    {
        var row = Assert.Single(await ResultAsync(World("submitted")));

        Assert.Equal(("0", "0", "PotentialDemandNotCommitted"), (Text(row, "gross"), Text(row, "shortage"), Text(row, "notices")));
        Assert.Equal(("evaluated,unchanged", null), (Case(row).Counts, Case(row).Write));
    }

    [Fact]
    public async Task An_issued_line_is_settled() => Assert.Empty(await ResultAsync(new(World()) { ["requisitionLines"] = [Line(1, 1, 8, issued: 8)] }));

    [Fact]
    public async Task What_is_still_to_arrive_and_what_is_in_inspection_is_not_recommended()
    {
        var world = World();
        Order(world, 4);
        world["receipts"] = [Row(("id", 1), ("status", "Submitted"), ("warehouse", 1))];
        world["receiptLines"] = [Row(("line", 1), ("receipt", 1), ("received", 1), ("rejected", null), ("holdRejected", null), ("resolved", null), ("action", null))];

        Assert.Equal("1", Text(Assert.Single(await ResultAsync(world)), "shortage"));   // 5 - (3 still to arrive + 1 in inspection)
    }

    [Theory]
    [InlineData("Closed", true, true)]
    [InlineData("Issued", false, true)]
    [InlineData("Issued", true, false)]
    public async Task Only_a_stock_line_of_an_active_issued_order_is_incoming(string status, bool active, bool stockLine)
    {
        var world = World();
        Order(world, 4);
        (world["orders"][0]["status"], world["orders"][0]["active"], world["orderLines"][0]["stockLine"]) = (status, active, stockLine);

        Assert.Equal("5", Text(Assert.Single(await ResultAsync(world)), "shortage"));
        Assert.Equal("""{"in":["Issued","Closed"]}""", Run()["sets"]!["orders"]!["where"]!["Status"]!.ToJsonString());   // a draft or approved order is not even read
    }

    [Theory]
    [InlineData(null, "3")]            // rejected: ordered again, so it still arrives
    [InlineData("CloseShort", "4")]
    public async Task A_rejected_quantity_arrives_again_unless_the_buyer_closed_it_short(string? action, string shortage)
    {
        var world = World();
        Order(world, 2);
        world["receipts"] = [Row(("id", 1), ("status", "Closed"), ("warehouse", 1))];
        world["receiptLines"] = [Row(("line", 1), ("receipt", 1), ("received", 1), ("rejected", 1), ("holdRejected", null), ("resolved", null), ("action", action))];

        Assert.Equal(shortage, Text(Assert.Single(await ResultAsync(world)), "shortage"));
    }

    [Theory]
    [InlineData(false, "5")]           // held: neither stock nor on its way
    [InlineData(true, "4")]            // the part rejected from the hold arrives again
    public async Task A_quantity_on_hold_counts_only_after_the_decision(bool resolved, string shortage)
    {
        var world = World();
        Order(world, 2);
        world["receipts"] = [Row(("id", 1), ("status", "Closed"), ("warehouse", 1))];
        world["receiptLines"] = [Row(("line", 1), ("receipt", 1), ("received", 2), ("rejected", null), ("holdRejected", resolved ? 1 : null), ("resolved", resolved ? new DateTime(2026, 12, 2) : null), ("action", null))];

        Assert.Equal(shortage, Text(Assert.Single(await ResultAsync(world)), "shortage"));
    }

    [Theory]
    [InlineData("BOX", 1, "IncomingUnitIncompatible")]
    [InlineData("EA", null, "IncomingWarehouseUnknown")]
    public async Task An_order_line_that_cannot_be_counted_blocks_the_result(string unit, int? warehouse, string code)
    {
        var world = World();
        Order(world, 4, unit, warehouse);

        var row = Assert.Single(await ResultAsync(world));

        Assert.Equal(code, Text(row, "blocking"));
        Assert.Equal(("evaluated,notDefinitive", null), (Case(row).Counts, Case(row).Write));
        Assert.Equal(("evaluated,notDefinitive", "update"), (Case(row, Current("open", "x")).Counts, Case(row, Current("open", "x")).Write));
    }

    [Theory]
    [InlineData("Open", null, "0", true)]
    [InlineData("Converted", "Draft", "0", true)]
    [InlineData("Converted", "Cancelled", "5", false)]
    public async Task What_procurement_already_has_is_not_recommended_again(string status, string? request, string shortage, bool covered)
    {
        var world = World();
        world["demands"] = [Row(("id", 9), ("item", 1), ("warehouse", 1), ("quantity", 5), ("status", status), ("request", request is null ? null : 4))];
        if (request is not null) world["requests"] = [Row(("id", 4), ("status", request))];

        var row = Assert.Single(await ResultAsync(world));

        Assert.Equal((shortage, covered), (Text(row, "shortage"), (bool)row["coveredByProcurement"]!));
    }

    [Fact]
    public async Task A_quantity_on_an_issued_order_is_incoming_and_no_longer_planned()
    {
        var world = World();
        Order(world, 4);
        world["orderLines"][0]["requestItem"] = 6m;
        world["demands"] = [Row(("id", 9), ("item", 1), ("warehouse", 1), ("quantity", 5), ("status", "Converted"), ("request", 4))];
        world["requests"] = [Row(("id", 4), ("status", "Approved"))];
        world["requestItems"] = [Row(("id", 6), ("demand", 9))];

        var row = Assert.Single(await ResultAsync(world));

        Assert.Equal(("1", "1", "0"), (Text(row, "needed"), Text(row, "plannedQuantity"), Text(row, "shortage")));
    }

    [Fact]
    public async Task Work_order_demand_has_no_warehouse_so_it_is_reported_and_blocks_the_material()
    {
        var world = World();
        world["workOrders"] = [Row(("id", 1), ("status", "InProgress"))];
        world["workOrderLines"] = [Row(("id", 1), ("workOrder", 1), ("item", 1), ("required", 4), ("uom", 1), ("supply", "Stock"))];
        world["usageLines"] = [Row(("workOrder", 1), ("item", 1), ("quantity", 1), ("returned", null))];

        var rows = await ResultAsync(world);

        Assert.Equal(2, rows.Count);
        var own = Assert.Single(rows, r => r.GetValueOrDefault("warehouse") is null);
        Assert.Equal(("3", "attribution"), (Text(own, "gross"), Case(own).Counts));
        var row = Assert.Single(rows, r => r.GetValueOrDefault("warehouse") is not null);
        Assert.Contains("RequiresWarehouseAttribution", Text(row, "blocking"));
        Assert.Equal("evaluated,notDefinitive", Case(row).Counts);
    }

    [Theory]
    [InlineData("DirectPurchase", "InProgress", "")]
    [InlineData("Stock", "Open", "")]
    [InlineData("Stock", "Strange", "UnknownLifecycleStatus")]
    public async Task A_work_order_line_that_is_not_stock_demand_yet_does_not_block(string supply, string status, string blocking)
    {
        var world = World();
        world["workOrders"] = [Row(("id", 1), ("status", status))];
        world["workOrderLines"] = [Row(("id", 1), ("workOrder", 1), ("item", 1), ("required", 4), ("uom", 1), ("supply", supply))];

        Assert.Equal(blocking, Text((await ResultAsync(world)).Single(r => r.GetValueOrDefault("warehouse") is not null), "blocking"));
    }

    [Fact]
    public async Task Two_stock_rows_without_a_location_are_ambiguous()
    {
        var row = Assert.Single(await ResultAsync(new(World()) { ["stockRows"] = [Stock(3), Stock(4)] }));

        Assert.Equal("NotCalculable,StockAmbiguousRows", Text(row, "blocking"));
        Assert.Equal("0", Text(row, "shortage"));
    }

    [Fact]
    public async Task No_stock_row_is_zero_stock_with_a_notice()
    {
        var row = Assert.Single(await ResultAsync(World(held: null)));
        Assert.Equal(("8", "StockNoRecord", ""), (Text(row, "shortage"), Text(row, "notices"), Text(row, "blocking")));
    }

    [Fact]
    public async Task The_same_inputs_change_nothing_and_a_changed_quantity_is_a_new_revision()
    {
        var first = Assert.Single(await ResultAsync(World()));
        var again = Assert.Single(await ResultAsync(World()));
        var more = Assert.Single(await ResultAsync(World(asked: 9)));

        Assert.Equal(first["fingerprint"], again["fingerprint"]);
        Assert.Equal("evaluated,unchanged", Case(again, Current("open", first["fingerprint"])).Counts);
        Assert.NotEqual(first["fingerprint"], more["fingerprint"]);
        Assert.Equal("evaluated,updated", Case(more, Current("open", first["fingerprint"])).Counts);
    }

    [Fact]
    public async Task A_resolved_shortage_closes_the_recommendation()
    {
        var row = Assert.Single(await ResultAsync(World(held: 20)));
        Assert.Equal(("evaluated,closed", "update"), (Case(row, Current("open", "x")).Counts, Case(row, Current("open", "x")).Write));
        Assert.Equal("evaluated,unchanged", Case(row).Counts);
        Assert.Equal("closed", (string)Run()["missing"]![0]!["count"]!);
    }

    [Theory]
    [InlineData(8, "S:1", 5, "evaluated,updated")]                    // changed, but no more is missing than at the dismissal
    [InlineData(8, "S:1", 4, "evaluated,updated,autoReopened")]       // the shortage grew
    [InlineData(8, "S:7", 9, "evaluated,updated,autoReopened")]       // a source that was not there
    public async Task A_dismissed_recommendation_opens_again_only_for_more_or_new_demand(int asked, string keys, int dismissed, string counts)
    {
        var world = World(asked: asked);
        world["dismissedKeys"] = [Row(("item", 1), ("warehouse", 1), ("keys", keys))];

        Assert.Equal(counts, Case(Assert.Single(await ResultAsync(world)), Current("dismissed", "x", dismissed)).Counts);
    }

    [Theory]
    [InlineData("", "", "2,1,3")]
    [InlineData("Dismissed", "", "3")]
    [InlineData("", "bear", "2,1,3")]
    [InlineData("", "wh-9", "")]
    public async Task The_list_shows_open_first_with_the_largest_shortage_and_filters(string status, string q, string ids)
    {
        var source = (JsonObject)ShippedDefinitions.Payload("data-source", "replenishment-list")["parameters"]!;
        Dictionary<string, object?> Head(int id, string state, int shortage) => Row(("id", id), ("item", 1), ("warehouse", 1), ("state", state), ("usable", 0), ("unreservedDemand", 0), ("shortage", shortage), ("definitive", true), ("lastEvaluated", null));
        var world = new Dictionary<string, Dictionary<string, object?>[]>
        {
            ["heads"] = [Head(1, "open", 2), Head(2, "open", 6), Head(3, "dismissed", 9)],
            ["materials"] = [Row(("id", 1), ("code", "M-1"), ("description", "Bearing"), ("uom", 1))], ["sites"] = [Row(("id", 1), ("code", "WH-1"))],
        };

        var rows = (await RunAsync((JsonObject)source["sets"]!, world, new() { ["status"] = status, ["q"] = q }))["rows"];

        Assert.Equal(ids, string.Join(",", rows.Select(r => RecordSets.TextOf(r["id"]))));
    }
}
