using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the reads of the material master, the inventory home and the receipts: who may read and make them, what the low-stock and critical filters add (the where entry <c>$when</c>),
/// and what a new receipt and its lines must hold. No database.
/// </summary>
public sealed class StockReadsShippedTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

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
    [InlineData("data-source", "material-items-grid", "MaterialItem.View")]
    [InlineData("data-source", "material-item-detail", "MaterialItem.View")]
    [InlineData("data-source", "material-item-imports", "MaterialItem.View")]
    [InlineData("data-source", "inventory-summary-materials", "MaterialItem.View")]
    [InlineData("data-source", "inventory-summary-stock", "MaterialItem.View")]
    [InlineData("data-source", "inventory-summary-reservations", "MaterialItem.View")]
    [InlineData("data-source", "inventory-summary-requisitions", "MaterialItem.View")]
    [InlineData("data-source", "irn-grid", "IRN.View")]
    [InlineData("data-source", "irn-detail", "IRN.View")]
    [InlineData("data-source", "irn-lines", "IRN.View")]
    [InlineData("data-source", "irn-history", "IRN.View")]
    [InlineData("data-source", "irn-dispositions", "IRN.View")]
    [InlineData("data-source", "irn-purchase-orders", "IRN.Create")]
    [InlineData("data-source", "irn-stock-materials", "IRN.Create")]
    [InlineData("action", "irn-create", "IRN.Create")]
    [InlineData("action", "irn-add-line", "IRN.Create")]
    public void Each_read_and_each_way_to_make_a_receipt_asks_its_right(string kind, string key, string permission)
        => Assert.Equal(permission, (string?)ShippedDefinitions.Payload(kind, key)["permission"]);

    [Fact]
    public void The_material_list_shows_low_stock_and_critical_items_only_when_asked()
    {
        var where = (JsonObject)Parameters("material-items-grid")["where"]!;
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
    [InlineData(1, null)]
    [InlineData(0, "The purchase order does not belong to this vendor.")]
    public void The_order_of_a_receipt_is_one_of_its_vendor(int ordersOfTheVendor, string? refusal)
        => Assert.Equal(refusal, Broken("warehouse.irn", new() { ["purchase-order"] = 5, ["vendor"] = 7 }, r => r.Counts.ToDictionary(c => c.Name, _ => (object?)ordersOfTheVendor)));

    [Fact]
    public void The_receiver_and_the_day_of_a_receipt_are_filled_by_the_system_and_never_posted()
    {
        var type = ModelRecords.Parse("warehouse", "irn", ShippedDefinitions.Payload("model", "warehouse.irn"));
        Assert.Equal(("$employee", "$now"), ((string?)type.Field("received-by")!.Default, (string?)type.Field("receiving-date")!.Default));
        var map = (JsonObject)ShippedDefinitions.Payload("action", "irn-create")["parameters"]!["map"]!;
        Assert.DoesNotContain(map, m => (string?)m.Value is "status" or "state" or "received-by" or "irn-number");
    }

    [Theory]
    [InlineData(1, "draft", null)]
    [InlineData(0, "draft", "Received quantity must be greater than zero.")]
    [InlineData(1, "submitted", "Lines can only be added while the IRN is in Draft status")]
    public void A_line_needs_a_quantity_above_zero_and_a_receipt_that_is_a_draft(int quantity, string state, string? refusal)
    {
        var broken = Broken("warehouse.irn-line", new() { ["received-quantity"] = (decimal)quantity, ["irn"] = 5 }, _ => new(), new() { ["state"] = state });
        if (refusal is null) Assert.Null(broken);
        else Assert.StartsWith(refusal, broken);
    }

    /// <summary>What the rules of a shipped model refuse a new row with: its counts are given, and every row it points to is <paramref name="looked"/>.</summary>
    private static string? Broken(string model, Dictionary<string, object?> values, Func<RecordRule, Dictionary<string, object?>> counts, Dictionary<string, object?>? looked = null)
    {
        var parts = model.Split('.');
        var rules = ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", model)).Rules!;
        var lookups = rules.ToDictionary(r => r, r => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>)r.Lookups.ToDictionary(l => l.Key, _ => (IReadOnlyDictionary<string, object?>)(looked ?? new())));
        var broken = RecordRules.Broken(rules, values, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), rules.ToDictionary(r => r, r => (IReadOnlyDictionary<string, object?>)counts(r)), DateTime.Now, lookups);
        return (string?)broken?.Message?["en"];
    }
}
