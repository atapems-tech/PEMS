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

    private static JsonObject Parameters(string source) => (JsonObject)ShippedDefinitions.Payload("source", source)["parameters"]!;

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
        Assert.False(RecordFilter.IsWhere(J("""{ "a": 1, "$when": [ { "param": "p", "where": { "a": 2 } } ] }""")));   // an entry of a where has one place
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "p", "where": { "a": 1 } }, { "param": "q", "where": { "a": 2 } } ] }""")));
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
        var payload = ShippedDefinitions.Payload("source", source);
        Assert.Equal("record", (string?)payload["provider"]);
        Assert.Equal("MaterialItem.View", (string?)payload["permission"]);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters((JsonObject)payload["parameters"]!));
    }

    [Fact]
    public void The_material_list_keeps_its_filters_its_order_and_its_cap()
    {
        var p = Parameters("material-items-grid");
        Assert.Equal("q", (string?)p["searchParam"]);
        Assert.Equal(["material-code", "description"], EntityJson.Names(p["search"]));
        Assert.Equal(["material-code"], EntityJson.Names(p["sort"]));
        Assert.Equal(2000, (int?)p["limit"]);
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
        var payload = ShippedDefinitions.Payload("source", source);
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
            Assert.DoesNotContain("\"provider\": \"computed\"", ShippedDefinitions.Text("screen", screen));
    }
}
