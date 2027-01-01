using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1446: a table, a grid, a record and filters that are written short give the same part as before (tools/unify/test_part_shapes.py holds the same cases).</summary>
public class PartShapesTests
{
    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static void Same(string expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(O(expected), actual), actual?.ToJsonString());

    [Theory]
    [InlineData("""{ "id": "lines", "table": "/d/order-lines?f.id={{params.id|url}}", "columns": [ "code" ], "tab": { "key": "lines" } }""",
        """
        { "id": "lines", "component": "def:related-table", "tab": { "key": "lines" },
          "inputs": { "id": "lines", "url": "/d/order-lines?f.id={{params.id|url}}", "idField": "id", "columns": [ "code" ] } }
        """)]
    // what the part says wins over the default, null takes one away, and "inputId" is the id the table is given
    [InlineData("""{ "id": "lines", "table": "/d/lines", "idField": null, "columns": [], "inputId": "order-lines" }""",
        """{ "id": "lines", "component": "def:related-table", "inputs": { "id": "order-lines", "url": "/d/lines", "columns": [] } }""")]
    [InlineData("""{ "id": "open", "grid": "/d/open", "settings": { "height": 320 }, "columns": [ "code" ] }""",
        """
        { "id": "open", "component": "data-grid", "settings": { "height": 320 }, "inputs": { "id": "open", "url": "/d/open", "columns": [ "code" ] } }
        """)]
    [InlineData("""{ "id": "head", "record": "/d/order-head", "fields": [ "code" ] }""",
        """
        { "id": "head", "component": "record-view", "inputs": { "id": "head", "fields": [ "code" ] },
          "bindings": { "record": { "source": "/d/order-head", "idField": "id", "id": "{{params.id}}" } } }
        """)]
    // a field of the filters shows the value of the page of its name, and says itself where its choices are read
    [InlineData("""
        { "id": "find", "inputId": "order-filters", "resetUrl": "/p/orders", "filters": [
          { "name": "q", "kind": "text" }, { "name": "state", "kind": "select", "source": "/d/order-states" }, { "name": "shop", "value": "1", "source": "/d/shops", "valueField": "id", "labelField": "name" } ] }
        """,
        """
        { "id": "find", "component": "page-filters",
          "inputs": { "id": "order-filters", "resetUrl": "/p/orders", "fields": [ { "name": "q", "kind": "text", "value": "{{params.q}}" }, { "name": "state", "kind": "select", "value": "{{params.state}}" }, { "name": "shop", "value": "1" } ] },
          "bindings": { "filterOptions": [ { "field": "state", "source": "/d/order-states", "valueField": "value" }, { "field": "shop", "source": "/d/shops", "valueField": "id", "labelField": "name" } ] } }
        """)]
    // the buttons of the rows: an action is posted, anything else is opened, and a method that is written stays
    [InlineData("""
        { "id": "lines", "table": "/d/lines", "columns": [ "code" ], "buttonsWidth": 140,
          "buttons": [ { "key": "edit", "url": "/f/line/{id}" }, { "key": "close", "url": "/a/line-close" }, { "key": "print", "url": "/a/line-print", "method": "get" } ] }
        """,
        """
        { "id": "lines", "component": "def:related-table", "inputs": { "id": "lines", "url": "/d/lines", "idField": "id", "columns": [ "code",
          { "key": "_actions", "type": "actions", "width": 140, "sortable": false, "filterable": false, "actions": [
            { "key": "edit", "url": "/f/line/{id}", "method": "get" }, { "key": "close", "url": "/a/line-close", "method": "post" }, { "key": "print", "url": "/a/line-print", "method": "get" } ] } ] } }
        """)]
    public void A_short_part_is_written_out(string written, string expected)
    {
        var part = O(written);
        Same(expected, PartShapes.Whole(part));
        Same(written, part);   // the stored part is not changed
        Same(expected, PartShapes.Whole(O(expected)));
    }

    /// <summary>A list or part may hide the column of its buttons; the buttons stay in the definition.</summary>
    [Theory]
    [InlineData("", 2)]
    [InlineData(""", "buttonsShown": true""", 2)]
    [InlineData(""", "buttonsShown": false""", 1)]
    public void The_column_of_the_buttons_is_shown_unless_the_part_says_no(string shown, int columns)
    {
        var whole = PartShapes.Whole(O($$"""{ "id": "a", "table": "/d/a", "columns": [ "code" ], "buttons": [ { "key": "edit", "url": "/f/a/{id}" } ]{{shown}} }"""))!;
        Assert.Equal(columns, whole["inputs"]!["columns"]!.AsArray().Count);
        Assert.Null(whole["inputs"]!["buttonsShown"]);
    }

    [Theory]
    [InlineData("""{ "id": "a", "component": "data-grid", "if": "${url}", "inputs": { "url": "/d/a" } }""")]
    [InlineData("""{ "id": "a", "list": "def:entity-list" }""")]
    [InlineData("""{ "id": "a", "table": 1 }""")]
    [InlineData("""{ "id": "a", "table": "/d/a", "inputs": "x" }""")]
    public void Any_other_part_stays_as_it_is(string written) => Same(written, PartShapes.Whole(O(written)));

    [Theory]
    [InlineData("""{ "id": "a", "component": "button", "if": "${url}", "visible": "params.a", "href": "/p/a" }""",
        """{ "id": "a", "component": "button", "if": "${url}", "visible": "params.a", "inputs": { "href": "/p/a" } }""")]
    [InlineData("""{ "id": "a", "component": "button", "inputs": { "permission": "A.View" }, "href": "/p/a" }""",
        """{ "id": "a", "component": "button", "inputs": { "permission": "A.View", "href": "/p/a" } }""")]
    [InlineData("""{ "id": "a", "chart": "/d/a", "col": { "lg": 6 }, "kind": "donut" }""",
        """{ "id": "a", "component": "def:entity-chart", "col": { "lg": 6 }, "inputs": { "url": "/d/a", "kind": "donut" } }""")]
    public void What_a_part_says_beside_its_own_words_is_what_its_component_is_given(string written, string whole) => Same(whole, PartShapes.Whole(O(written)));

    [Theory]
    [InlineData("""{ "screen": { "page": { "regions": { "main": [ PART ] } } } }""")]
    [InlineData("""{ "components": { "c": { "payload": { "instances": [ PART ] } } } }""")]
    public void The_parts_of_a_component_and_of_the_page_of_a_screen_are_written_the_same_way(string place)
    {
        var written = O(place.Replace("PART", """{ "id": "a", "table": "/d/a" }""", StringComparison.Ordinal));
        var whole = """{ "id": "a", "component": "def:related-table", "inputs": { "id": "a", "url": "/d/a", "idField": "id" } }""";
        Same(place.Replace("PART", whole, StringComparison.Ordinal), PartShapes.WholeSections(written));
    }

    [Fact]
    public void The_figures_of_a_part_are_written_out_in_a_screen_too()
    {
        var written = O("""{ "screen": { "page": { "regions": { "main": [ { "source": "/d/shop.order.totals", "tiles": [ { "id": "all", "label": "All", "value": "all" } ] } ] } } } }""");
        Same("""
            { "main": [ { "id": "all", "component": "kpi-tile", "inputs": { "label": "All" },
              "bindings": { "record": { "source": "/d/shop.order.totals", "first": true, "map": { "value": "all" } } } } ] }
            """, PartShapes.WholeSections(written)["screen"]!["page"]!["regions"]);
    }

    [Fact]
    public void A_screen_names_its_columns_and_its_figures_get_names_and_keep_their_place()
    {
        var written = O("""
            { "screen": { "page": { "regions": { "main": [
              { "id": "sums", "source": "/d/shop.order.totals", "tiles": [ { "value": "all" }, { "value": "late" } ] },
              { "id": "same", "table": "/d/orders", "columns": [ "colour", { "key": "code" } ] } ] } } } }
            """);
        var parts = PartShapes.WholeSections(written)["screen"]!["page"]!["regions"]!["main"]!.AsArray();
        Assert.Equal(["sums", "sums-2", "same"], parts.Select(p => (string?)p!["id"]));
        Assert.Equal(["colour", "code"], parts[2]!["inputs"]!["columns"]!.AsArray().Select(c => (string?)c!["key"]));

        const string main = "/screen/page/regions/main/";
        Assert.Equal(main + "0/tiles/1", PartShapes.StoredPlace(written, main + "1/inputs/label"));
        Assert.Equal(main + "1/inputs/url", PartShapes.StoredPlace(written, main + "2/inputs/url"));
        Assert.Equal("/screen/page/permission", PartShapes.StoredPlace(written, "/screen/page/permission"));
    }

    [Fact]
    public void A_page_gives_the_whole_part_with_the_columns_of_the_model()
    {
        var page = DefinitionSections.Expand("model", "shop.order", O("""
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ],
              "detail": { "order": { "title": { "en": "Order", "fa": "سفارش" }, "reads": { "order-same": { "where": { "id": "param:id" } } },
                "parts": { "content": [ { "id": "same", "table": "/d/order-same?f.id={{params.id|url}}", "columns": [ "code" ] } ] } } } }
            """)).Definitions.Single(d => d.Kind == "page");
        var part = JsonNode.Parse(page.PayloadJson)!["regions"]!["content"]![0]!;
        Assert.Equal("def:related-table", (string?)part["component"]);
        Same("""{ "key": "code", "header": { "en": "Code", "fa": "کد" } }""", part["inputs"]!["columns"]![0]);
    }
}
