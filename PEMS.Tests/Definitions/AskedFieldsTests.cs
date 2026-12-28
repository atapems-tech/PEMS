using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>What a form, a page and a source say once (tools/unify/test_asked_fields.py holds the same cases).</summary>
public class AskedFieldsTests
{
    private const string Fields = """
        "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text" }, { "slug": "due-date", "type": "date" },
            { "slug": "supplier", "type": "lookup", "target": "shop.supplier" }, { "slug": "is-late", "type": "bool" } ]
        """;

    private const string Lines = """[ "code", { "field": "due-date" }, { "field": "supplier" }, { "name": "note" } ]""";

    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject Given(string kind, string key, string sections)
    {
        var problems = new List<DefinitionFieldError>();
        var given = ModelSections.Read(StepShapes.Whole(O($$"""{ {{Fields}}, {{sections}} }""")), problems);
        Assert.Empty(problems);
        return O(given.Single(d => d.Kind == kind && d.Key == key).PayloadJson);
    }

    private static void Same(string expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual?.ToJsonString());

    [Theory]
    [InlineData("""{ "handler": "record.create" }""", """{ "code": "code", "dueDate": "due-date", "supplierId": "supplier" }""")]
    [InlineData("""{ "handler": "record.update", "map": [ "*", "isLate", { "dueDate": null, "reason": "code" } ] }""",
        """{ "code": "code", "supplierId": "supplier", "isLate": "is-late", "reason": "code" }""")]
    [InlineData("""{ "handler": "record.save", "map": [ "code" ] }""", """{ "code": "code" }""")]
    public void A_write_without_a_map_saves_what_the_form_asks(string save, string map)
        => Same(map, Given("action", "x", $$""" "form": { "x": { "title": { "en": "X", "fa": "X" }, "save": {{save}}, "fields": {{Lines}} } } """)["parameters"]!["map"]);

    [Theory]
    [InlineData("edit", "record.update", """{ "supplierId": "supplier" }""")]
    [InlineData("create", "record.create", """{ "code": "code", "supplierId": "supplier" }""")]
    public void A_way_of_the_form_saves_the_fields_it_asks_and_an_update_none_that_is_only_shown(string mode, string handler, string map)
        => Same(map, Given("action", "x-" + mode, $$"""
            "form": { "x": { "title": { "en": "X", "fa": "X" }, "fields": {{Lines}},
                "{{mode}}": { "fields": { "code": { "readOnly": true }, "dueDate": null }, "save": { "handler": "{{handler}}" } } } }
            """)["parameters"]!["map"]);

    [Fact]
    public void A_step_has_the_posted_values_without_naming_them_and_a_step_on_another_model_says_its_own()
    {
        var steps = Given("action", "x", $$"""
            "form": { "x": { "title": { "en": "X", "fa": "X" }, "fields": {{Lines}}, "save": { "steps": [
                { "handler": "record.create", "map": [ "*", { "dueDate": null } ], "values": { "code": "step:n.code" } },
                { "handler": "record.create", "recordType": "shop.note", "map": { "note": "text" }, "values": { "field": [ "note" ] } } ] } } }
            """)["parameters"]!["steps"]!;
        Same("""{ "code": "code", "supplierId": "supplier" }""", steps[0]!["parameters"]!["map"]);
        Same("""{ "code": "step:n.code" }""", steps[0]!["values"]);
        Same("""{ "note": "text" }""", steps[1]!["parameters"]!["map"]);
        Same("""{ "note": "field:note" }""", steps[1]!["values"]);
    }

    [Fact]
    public void The_values_of_one_source_are_a_list()
        => Same("""{ "reason": "field:reason", "note": "step:v.note", "code": "step:v.code", "who": "context:who", "a": "literal:1" }""",
            StepShapes.WholeValues(O("""{ "field": [ "reason" ], "step:v": [ "note", "code" ], "context": [ "who" ], "a": "literal:1" }""")));

    [Fact]
    public void A_line_nothing_names_has_the_title_of_the_field_of_the_model()
    {
        const string sections = """
            "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "awarded-bid", "type": "text", "title": { "en": "X", "fa": "X" } } ],
            "detail": { "o": { "title": { "en": "O", "fa": "O" }, "parts": { "content": [
                { "id": "t", "component": "def:related-table", "inputs": { "url": "/d/other", "columns": [ "awardedBid", "nothing" ] } },
                { "id": "f", "component": "page-filters", "inputs": { "fields": [ "awardedBid" ] } } ] } } }
            """;
        var page = O(ModelSections.Read(StepShapes.Whole(O("{ " + sections + " }")), new List<DefinitionFieldError>()).Single(d => d.Kind == "page").PayloadJson);
        var content = page["regions"]!["content"]!;
        Same("""[ { "key": "awardedBid", "header": { "en": "X", "fa": "X" } }, { "key": "nothing" } ]""", content[0]!["inputs"]!["columns"]);
        Same("""{ "en": "X", "fa": "X" }""", content[1]!["inputs"]!["fields"]![0]!["label"]);
    }

    [Fact]
    public void A_source_that_opens_its_rows_says_the_permission_once()
    {
        var source = Given("data-source", "rows", """ "sources": { "rows": { "permission": "Shop.View", "opensRows": true, "fields": [ "code" ] } } """);
        Assert.Equal(("Shop.View", "Shop.View"), ((string?)source["permission"], (string?)source["parameters"]!["permission"]));
        Assert.False(source.ContainsKey("opensRows"));
    }

    [Fact]
    public void A_record_names_a_field_by_the_second_name_its_rows_give_it()
    {
        var page = Given("page", "o", """
            "detail": { "o": { "title": { "en": "O", "fa": "O" }, "parts": { "content": [ { "id": "r", "component": "record-view",
                "inputs": { "id": "r", "fields": [ "dueDate" ] }, "bindings": { "record": { "source": "/d/head", "idField": "id", "id": "1" } } } ] },
                "reads": { "head": { "fields": [ "dueDate" ] } } } }
            """);
        var line = page["regions"]!["content"]![0]!["inputs"]!["fields"]![0]!;
        Assert.Equal(("dueDate", "date"), ((string?)line["key"], (string?)line["type"]));
    }
}
