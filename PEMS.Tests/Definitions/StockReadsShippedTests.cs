using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the reads of the material master and of the inventory home as sources of the models warehouse.material-item, warehouse.import-row and of the screen
/// core.inventory (they were MaterialItemReads, MaterialItemPages, InventorySummary and four named queries), and the where entry "$when" the low-stock and critical filters use.
/// Spec tests of the shapes; the reads against a database are not covered here.
/// </summary>
public sealed class StockReadsShippedTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    private static string[] Names(JsonNode? list) => list is JsonArray a ? a.Select(x => x is JsonObject o ? (string?)o["name"] ?? "" : (string?)x ?? "").ToArray() : [];
    /// <summary>The text of a shipped screen file as it is written (a screen is a container: its pages, forms, sources and actions in one file).</summary>
    private static string ScreenFile(string key) => File.ReadAllText(Directory.GetFiles(ShippedDefinitions.Folder, key + ".json", SearchOption.AllDirectories).Single());

    private static JsonObject Parameters(string source) => (JsonObject)ShippedDefinitions.Payload("data-source", source)["parameters"]!;

    private static Func<string, string?> Asked(params (string Name, string Value)[] values) => name => values.FirstOrDefault(v => v.Name == name).Value;

    [Fact]
    public void A_when_entry_holds_only_while_the_request_asks_for_it()
    {
        var where = J("""{ "is-active": true, "$when": [ { "param": "lowOnly", "where": { "$expr": "row['on-hand'] <= 0" } }, { "param": "scope", "equals": "mine", "where": { "owner": "$userEmployee" } } ] }""");
        Assert.True(RecordFilter.IsWhere(where));

        var none = RecordWhereWhen.Apply(where, Asked())!;
        Assert.Equal(["is-active"], none.Select(p => p.Key));

        var low = RecordWhereWhen.Apply(where, Asked(("lowOnly", " TRUE ")))!;
        Assert.Equal(["is-active", "$expr"], low.Select(p => p.Key));

        var other = RecordWhereWhen.Apply(where, Asked(("lowOnly", "false"), ("scope", "mine")))!;
        Assert.Equal(["is-active", "owner"], other.Select(p => p.Key));

        var without = J("""{ "is-active": true }""");
        Assert.Same(without, RecordWhereWhen.Apply(without, Asked(("lowOnly", "true"))));
        Assert.Null(RecordWhereWhen.Apply(null, null));
    }

    [Fact]
    public void A_when_entry_names_its_fields_and_its_shape_is_checked()
    {
        var where = J("""{ "a": 1, "$when": [ { "param": "p", "where": { "b": 2, "exists": { "model": "wq.part", "match": { "owner": "id" } } } } ] }""");
        Assert.Equal(["a", "b", "id"], RecordWhere.FieldNames(where));

        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "p" } ] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "p", "where": {} } ] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "p", "where": { "a": 1 }, "extra": 1 } ] }""")));
        Assert.True(RecordFilter.IsWhere(J("""{ "a": 1, "$when": [ { "param": "p", "where": { "a": 2 } } ] }""")));   // SCRUM-1082: the two conditions are joined, none replaces the other
        Assert.True(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "p", "where": { "a": 1 } }, { "param": "q", "where": { "a": 2 } } ] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "p", "where": { "$when": [ { "param": "q", "where": { "a": 1 } } ] } } ] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "p", "where": { "a": { "byParam": "x" } } } ] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$or": [ { "a": 1 }, { "$when": [ { "param": "p", "where": { "b": 1 } } ] } ] }""")));
    }

    [Theory]
    [InlineData("material-items-grid")]
    [InlineData("material-item-detail")]
    [InlineData("material-item-imports")]
    public void The_shipped_material_reads_are_valid_record_grids_under_the_view_permission(string source)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        Assert.Equal("record", (string?)payload["provider"]);
        Assert.Equal("MaterialItem.View", (string?)payload["permission"]);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters((JsonObject)payload["parameters"]!));
    }

    [Fact]
    public void The_material_list_keeps_its_filters_its_order_and_no_cap()
    {
        var p = Parameters("material-items-grid");
        Assert.Equal("q", (string?)p["searchParam"]);
        Assert.Equal(["material-code", "description"], Names(p["search"]));
        Assert.Equal(["material-code"], Names(p["sort"]));
        Assert.Null(p["limit"]);   // SCRUM-1384: every row, paged
        var where = (JsonObject)p["where"]!;
        Assert.True((bool?)where["is-active"]);
        Assert.Equal("param:categoryId?", (string?)where["category"]);

        var asked = RecordWhereWhen.Apply(where, Asked(("lowStockOnly", "true"), ("criticalOnly", "true")))!;
        Assert.True((bool?)asked["is-critical"]);
        var low = (JsonObject)asked[RecordWhere.Exists]!;
        Assert.Equal("warehouse.stock", (string?)low["model"]);
        Assert.True((bool?)low["where"]!["is-active"]);
        Assert.Contains("row['on-hand-quantity'] - row['reserved-quantity'] <= row['reorder-point']", (string?)low["expr"]);

        var plain = RecordWhereWhen.Apply(where, Asked())!;
        Assert.False(plain.ContainsKey(RecordWhere.Exists));
        Assert.False(plain.ContainsKey("is-critical"));
    }

    [Theory]
    [InlineData("inventory-summary-materials", "materials", "stockItems", "critical")]
    [InlineData("inventory-summary-stock", "outOfStock")]
    [InlineData("inventory-summary-reservations", "reservations")]
    [InlineData("inventory-summary-requisitions", "pendingRequisitions")]
    public void The_counts_of_the_inventory_home_are_record_aggregates(string source, params string[] measures)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        Assert.Equal("record-aggregate", (string?)payload["provider"]);
        Assert.Equal("MaterialItem.View", (string?)payload["permission"]);
        var parameters = (JsonObject)payload["parameters"]!;
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(parameters));
        Assert.Equal(measures, ((JsonArray)parameters["measures"]!).Select(m => (string?)m!["name"]));
    }

    [Fact]
    public void The_named_queries_of_the_material_pages_are_gone()
    {
        foreach (var screen in new[] { "core.inventory", "core.material-items", "core.material-item-details" })
            Assert.DoesNotContain("\"provider\": \"computed\"", ShippedDefinitions.ContainerText("screen", screen));
    }

    // ------------------------------------------------------------------ IRN: list, head, lines, history, disposition records, options, create and add line

    [Theory]
    [InlineData("irn")]
    [InlineData("irn-line")]
    [InlineData("irn-history")]
    [InlineData("irn-disposition")]
    public void The_receipt_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(ModelRecords.Parse("warehouse", slug, ShippedDefinitions.Payload("model", "warehouse." + slug).ToJsonString()).Fields);

    [Theory]
    [InlineData("irn-grid")]
    [InlineData("irn-detail")]
    [InlineData("irn-lines")]
    [InlineData("irn-history")]
    [InlineData("irn-dispositions")]
    public void The_shipped_receipt_reads_are_valid_record_grids_under_the_view_permission(string source)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        Assert.Equal("record", (string?)payload["provider"]);
        Assert.Equal("IRN.View", (string?)payload["permission"]);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters((JsonObject)payload["parameters"]!));
    }

    [Fact]
    public void The_receipt_list_keeps_its_filter_its_order_and_no_cap()
    {
        var p = Parameters("irn-grid");
        Assert.Equal(["-receiving-date", "-id"], Names(p["sort"]));
        Assert.Null(p["limit"]);   // SCRUM-1384: every row, paged
        Assert.True((bool?)p["where"]!["is-active"]);
        Assert.Equal("param:status?", (string?)p["where"]!["state"]);   // the page still asks by the stored name; the field is the status of the flow
        Assert.Equal("lineCount", (string?)p["counts"]![0]!["name"]);
    }

    [Theory]
    [InlineData("irn-purchase-orders", "core.purchase-order")]
    [InlineData("irn-stock-materials", "warehouse.material-item")]   // SCRUM-1384: searched on the server, without a number
    public void The_choices_of_a_receipt_are_records_read_with_the_create_permission(string source, string model)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        Assert.Equal("record-options", (string?)payload["provider"]);
        Assert.Equal("IRN.Create", (string?)payload["permission"]);
        Assert.Equal(model, (string?)payload["parameters"]!["recordType"]);
        Assert.Null(payload["parameters"]!["limit"]);
    }

    [Theory]
    [InlineData("irn-create", "warehouse.irn")]
    [InlineData("irn-add-line", "warehouse.irn-line")]
    public void Create_and_add_line_are_record_creates_with_the_permission_their_operation_had(string action, string recordType)
    {
        var payload = ShippedDefinitions.Payload("action", action);
        Assert.Equal("record.create", (string?)payload["handler"]);
        Assert.Equal("IRN.Create", (string?)payload["permission"]);
        Assert.Equal(recordType, (string?)payload["parameters"]!["recordType"]);
    }

    [Fact]
    public void A_new_receipt_is_a_draft_of_the_users_employee_and_its_order_is_the_vendors()
    {
        var type = ModelRecords.Parse("warehouse", "irn", ShippedDefinitions.Payload("model", "warehouse.irn").ToJsonString());
        Assert.Equal("status", type.Field("state")!.Type);   // a new receipt starts in the first status of the flow warehouse.irn (draft, stored as Draft)
        Assert.Equal("$employee", (string?)type.Field("received-by")!.Default);
        Assert.Equal("$now", (string?)type.Field("receiving-date")!.Default);
        var rule = Assert.Single(type.Rules!);
        Assert.Equal("purchase-order", rule.Field);
        var count = Assert.Single(rule.Counts);
        Assert.Equal("PurchaseOrder", count.Entity);
        Assert.Equal(["PoId", "VendorId"], count.Match!.Select(m => m.Key));
        // the create posts only what the form sends: the status and the receiver are never posted
        var map = (JsonObject)ShippedDefinitions.Payload("action", "irn-create")["parameters"]!["map"]!;
        Assert.DoesNotContain(map, m => (string?)m.Value is "status" or "state" or "received-by" or "irn-number");
    }

    [Fact]
    public void A_line_needs_a_quantity_above_zero_and_a_receipt_that_is_a_draft()
    {
        var type = ModelRecords.Parse("warehouse", "irn-line", ShippedDefinitions.Payload("model", "warehouse.irn-line").ToJsonString());
        Assert.Equal(5, type.Rules!.Count);   // the two of a new line and the three of the disposition and hold quantities (IrnFlowShippedTests)
        Assert.Equal("received-quantity", type.Rules[0].Field);
        Assert.Equal("create", type.Rules[1].On);
        Assert.Equal("irn", type.Rules[1].Lookups["receipt"]);
        Assert.Contains("'draft'", type.Rules[1].When);
    }

    [Fact]
    public void The_receipt_pages_read_the_models_and_keep_only_the_operations_of_the_lifecycle()
    {
        Assert.DoesNotContain("\"provider\": \"operation\"", ShippedDefinitions.ContainerText("screen", "core.irn-receipts"));
        Assert.DoesNotContain("operation.invoke", ShippedDefinitions.ContainerText("screen", "core.irn-receipts"));
        var details = ShippedDefinitions.ContainerText("screen", "core.irn-details");
        foreach (var gone in new[] { "\"Lines\"", "\"History\"", "\"Dispositions\"", "\"StockMaterials\"", "\"AddLine\"" }) Assert.DoesNotContain("\"action\": " + gone, details);
    }
}
