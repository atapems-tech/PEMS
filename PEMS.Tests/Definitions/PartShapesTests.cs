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
          "inputs": { "id": "lines", "url": "/d/order-lines?f.id={{params.id|url}}", "idField": "id", "density": "compact", "columns": [ "code" ] } }
        """)]
    // what the part says wins over the default, null takes one away, and "inputs" holds a name the part has itself
    [InlineData("""{ "id": "lines", "table": "/d/lines", "idField": "lineId", "density": null, "columns": [], "inputs": { "id": "order-lines" } }""",
        """{ "id": "lines", "component": "def:related-table", "inputs": { "id": "order-lines", "url": "/d/lines", "idField": "lineId", "columns": [] } }""")]
    [InlineData("""{ "id": "open", "grid": "/d/open", "settings": { "height": 320 }, "columns": [ "code" ] }""",
        """
        { "id": "open", "component": "data-grid", "settings": { "variant": "embedded", "density": "compact", "height": 320 }, "inputs": { "id": "open", "url": "/d/open", "columns": [ "code" ] } }
        """)]
    [InlineData("""{ "id": "head", "record": "/d/order-head", "fields": [ "code" ] }""",
        """
        { "id": "head", "component": "record-view", "inputs": { "id": "head", "fields": [ "code" ] },
          "bindings": { "record": { "source": "/d/order-head", "idField": "id", "id": "{{params.id}}" } } }
        """)]
    // a field of the filters shows the value of the page of its name, and says itself where its choices are read
    [InlineData("""
        { "id": "find", "inputs": { "id": "order-filters", "resetUrl": "/p/orders" }, "filters": [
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
        { "id": "lines", "component": "def:related-table", "inputs": { "id": "lines", "url": "/d/lines", "idField": "id", "density": "compact", "columns": [ "code",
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

    [Theory]
    [InlineData("""{ "id": "a", "component": "data-grid", "inputs": { "url": "/d/a" } }""")]
    [InlineData("""{ "id": "a", "list": "def:entity-list" }""")]
    [InlineData("""{ "id": "a", "table": 1 }""")]
    [InlineData("""{ "id": "a", "table": "/d/a", "inputs": "x" }""")]
    public void Any_other_part_stays_as_it_is(string written) => Same(written, PartShapes.Whole(O(written)));

    private const string Likes = """
        { "content": [ { "id": "open", "table": "/d/open", "title": "Open", "idField": "lineId", "columns": [ "code", "name" ], "tab": { "key": "a" } },
                       { "id": "closed", "like": "open", "table": "/d/closed", "idField": null } ] }
        """;

    [Fact]
    public void A_part_that_is_like_another_takes_what_it_does_not_write_itself()
    {
        var regions = O(Likes);
        var whole = (JsonObject)PartLikes.Whole(regions)!;
        Same("""{ "id": "closed", "table": "/d/closed", "columns": [ "code", "name" ] }""", whole["content"]![1]);
        Same(Likes, regions);   // the stored page is not changed
        Assert.Same(whole, PartLikes.Whole(whole));
        Same("""{ "id": "closed", "component": "def:related-table", "inputs": { "id": "closed", "url": "/d/closed", "idField": "id", "density": "compact", "columns": [ "code", "name" ] } }""",
            PartShapes.WholeRegions(regions)["content"]![1]);
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("closed")]   // itself, which is like another one
    public void A_part_like_none_is_refused(string like)
    {
        var regions = O(Likes);
        regions["content"]![1]!["like"] = like;
        Assert.Throws<FormatException>(() => PartLikes.Whole(regions));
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
