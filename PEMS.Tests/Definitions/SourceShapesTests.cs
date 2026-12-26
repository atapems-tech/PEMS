using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1446: a source that names no provider is read by what it says (tools/unify/test_part_shapes.py holds the same cases).</summary>
public class SourceShapesTests
{
    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject Shop(string open)
    {
        var shop = O($$"""
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ],
              "sources": { "order-all": { "title": { "en": "Orders", "fa": "سفارش‌ها" }, "permission": "Shop.View", "fields": [ "id", "code" ], "where": { "state": "open" }, "sort": [ "code" ] }, {{open}} } }
            """);
        foreach (var (_, source) in (JsonObject)shop["sources"]!) if (source!["title"] is null) source["title"] = O("""{ "en": "Open", "fa": "باز" }""");
        return shop;
    }

    private static JsonObject Source(JsonObject payload, string key)
        => O(DefinitionSections.Expand("model", "shop.order", payload).Definitions.Single(d => d.Kind == "data-source" && d.Key == key).PayloadJson);

    [Theory]
    [InlineData("""{ "stages": [ { "limit": 1 } ], "source": "order-all" }""", "rows-pipeline")]
    [InlineData("""{ "measures": [ { "name": "n" } ] }""", "record-aggregate")]
    [InlineData("""{ "parameters": { "measures": [ { "name": "n" } ] } }""", "record-aggregate")]
    [InlineData("""{ "stages": [], "provider": "rows-union" }""", "rows-union")]
    [InlineData("""{ "fields": [ "id" ] }""", "record")]
    public void What_a_source_says_names_its_provider(string written, string provider)
        => Assert.Equal(provider, ModelSections.ProviderOf(O(written)));

    [Fact]
    public void A_source_of_measures_is_an_aggregate_of_the_model()
    {
        var count = Source(Shop(""" "order-count": { "title": { "en": "Count", "fa": "شمار" }, "measures": [ { "name": "n" } ] } """), "order-count");
        Assert.Equal(("record-aggregate", "shop.order"), ((string?)count["provider"], (string?)count["parameters"]!["recordType"]));
        Assert.Null(count["parameters"]!["fields"]);   // the fields are asked for the rows of a model only
    }
}
