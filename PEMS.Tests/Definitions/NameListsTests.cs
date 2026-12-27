using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1479: names that only repeat each other are a list (tools/unify/test_name_lists.py holds the same cases).</summary>
public class NameListsTests
{
    private const string Model = """
        "model": { "module": "shop", "slug": "order" },
        "fields": [ { "slug": "issue-date", "type": "date" }, { "slug": "supplier", "type": "lookup", "target": "shop.supplier" }, { "slug": "number", "type": "text" } ]
        """;

    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject Parameters(string kind, string section, string entry)
    {
        var problems = new List<DefinitionFieldError>();
        var given = ModelSections.Read(StepShapes.Whole(O($$"""{ {{Model}}, "{{section}}": { "x": {{entry}} } }""")), problems);
        Assert.Empty(problems);
        return (JsonObject)O(given.Single(d => d.Kind == kind).PayloadJson)["parameters"]!;
    }

    private static void Same(string expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual?.ToJsonString());

    [Theory]
    [InlineData("""["issueDate", "supplierId", "number", "isActive"]""", """["issue-date", "supplier", "number", "is-active"]""",
        """{ "issueDate": "issue-date", "supplierId": "supplier", "isActive": "is-active" }""")]
    // read twice, once hidden: it is read once and shown
    [InlineData("""["id", { "name": "issueDate", "hidden": true }, "issue-date"]""", """["id", "issue-date"]""", """{ "issueDate": "issue-date" }""")]
    [InlineData("""["id", "issue-date"]""", """["id", "issue-date"]""", null)]
    public void A_source_reads_a_field_under_its_camel_name(string fields, string read, string? second)
    {
        var asked = Parameters("data-source", "sources", $$"""{ "fields": {{fields}} }""");
        Same(read, asked["fields"]);
        if (second is null) Assert.False(asked.ContainsKey("as")); else Same(second, asked["as"]);
    }

    [Fact]
    public void A_source_that_lists_no_fields_names_them_in_as()
        => Same("""{ "issueDate": "issue-date", "orderId": "id" }""",
            Parameters("data-source", "sources", """{ "recordType": "shop.order", "as": ["issueDate", { "orderId": "id" }] }""")["as"]);

    [Fact]
    public void Rows_of_another_model_name_their_lookup_in_full()
        => Same("""{ "supplierId": "supplier-id" }""", Parameters("data-source", "sources", """{ "recordType": "shop.invoice", "fields": ["supplierId"] }""")["as"]);

    [Fact]
    public void A_record_type_from_before_the_models_keeps_its_names()
        => Same("""["issueDate"]""", Parameters("data-source", "sources", """{ "recordType": "shop-invoice", "fields": ["issueDate"] }""")["fields"]);

    [Fact]
    public void A_join_and_a_union_take_columns_under_their_own_names()
    {
        var stages = Parameters("data-source", "sources", """
            { "source": "a", "stages": [ { "join": { "source": "b", "match": { "id": "id" }, "columns": ["code", { "itemName": "name" }] } }, { "union": { "source": "c", "columns": ["id"] } } ] }
            """)["stages"]!;
        Same("""{ "code": "code", "itemName": "name" }""", stages[0]!["join"]!["columns"]);
        Same("""{ "id": "id" }""", stages[1]!["union"]!["columns"]);
    }

    [Fact]
    public void A_converted_model_names_only_the_old_names_that_are_not_the_camel_case_of_the_field()
    {
        var model = Model.Replace("\"slug\": \"order\"", """
            "slug": "order", "legacy": { "recordType": "shop-order", "columns": { "no": "number" }, "choices": [ { "column": "kindId", "field": "order-kind" } ] }
            """, StringComparison.Ordinal).Replace("[ {", """[ { "slug": "order-kind", "type": "choice" }, {""", StringComparison.Ordinal);
        var head = DefinitionSections.Expand("model", "shop.order", O($$"""{ {{model}} }""")).Definitions.Single(d => d.Kind == "model");
        Same("""{ "no": "number", "issueDate": "issue-date", "supplierId": "supplier" }""", O(head.PayloadJson)["legacy"]!["columns"]);
    }

    [Theory]
    [InlineData("model", "true", """{ "recordType": "shop-order" }""")]
    [InlineData("model", """{ "views": [ "orders", { "key": "late", "columns": { "no": "number" } } ] }""",
        """{ "recordType": "shop-order", "views": [ { "key": "orders" }, { "key": "late", "columns": { "no": "number" } } ] }""")]
    [InlineData("flow", """{ "stages": [ "planned" ], "completed": "done" }""",
        """{ "recordType": "shop-order", "workflow": "shop-order", "stages": { "planned": "planned" }, "completed": "done" }""")]
    [InlineData("flow", """{ "stages": [ "planned" ], "objectTypes": [ "Order" ] }""", """{ "stages": { "planned": "planned" }, "objectTypes": [ "Order" ] }""")]
    public void An_old_name_that_can_be_guessed_is_not_written(string kind, string said, string whole)
        => Same(whole, kind == "model" ? LegacyShapes.OfModel(JsonNode.Parse(said), new JsonArray(), "shop.order") : LegacyShapes.OfFlow(JsonNode.Parse(said), "shop.order"));

    [Fact]
    public void The_designer_writes_the_maps_of_an_entry_out_before_it_changes_them()
    {
        var entry = O("""{ "save": { "steps": [ { "handler": "record.create", "parameters": { "map": ["issueDate"] } } ] }, "edit": { "save": { "map": ["number"] } } }""");
        new ModelFieldLines(O($$"""{ {{Model}} }""")).WriteMaps(entry);
        Same("""{ "issueDate": "issue-date" }""", entry["save"]!["steps"]![0]!["parameters"]!["map"]);
        Same("""{ "number": "number" }""", entry["edit"]!["save"]!["map"]);
    }

    [Theory]
    [InlineData("""{ "handler": "record.create", "map": ["issueDate", "number", { "from": "supplier" }] }""")]
    [InlineData("""{ "steps": [ { "handler": "record.create", "map": ["issueDate", "number", { "from": "supplier" }] } ] }""")]
    public void A_write_fills_the_fields_its_list_names(string action)
    {
        var asked = Parameters("action", "actions", action);
        Same("""{ "issueDate": "issue-date", "number": "number", "from": "supplier" }""", (asked["steps"]?[0]?["parameters"] ?? asked)["map"]);
    }
}
