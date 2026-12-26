using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1446: a source that is like another one asks the same as before, and a change in one never changes the other (tools/unify/test_source_likes.py holds the same cases).</summary>
public class SourceLikesTests
{
    private const string Open = """ "order-open": { "like": "order-all", "where": { "state": "open" }, "sort": null } """;

    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject Shop(string open = Open, string filter = """{ "state": { "in": [ "open", "closed" ] } }""")
    {
        var shop = O($$"""
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ],
              "sources": { "order-all": { "title": { "en": "Orders", "fa": "سفارش‌ها" }, "permission": "Shop.View", "fields": [ "id", "code" ], "where": {{filter}}, "sort": [ "code" ] }, {{open}} } }
            """);
        foreach (var (_, source) in (JsonObject)shop["sources"]!) if (source!["title"] is null) source["title"] = O("""{ "en": "Open", "fa": "باز" }""");
        return shop;
    }

    private static JsonObject Source(JsonObject payload, string key)
        => O(DefinitionSections.Expand("model", "shop.order", payload).Definitions.Single(d => d.Kind == "data-source" && d.Key == key).PayloadJson);

    [Fact]
    public void A_source_takes_what_it_does_not_write_itself()
    {
        var asked = Source(Shop(), "order-open");
        Assert.Equal("Shop.View", (string?)asked["permission"]);
        Assert.True(JsonNode.DeepEquals(O("""{ "recordType": "shop.order", "fields": [ "id", "code" ], "where": { "state": "open" } }"""), asked["parameters"]), asked.ToJsonString());
    }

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

    [Theory]
    [InlineData(""" "order-open": { "like": "order-gone" } """)]
    [InlineData(""" "order-open": { "like": "order-open" } """)]
    public void A_source_like_none_is_a_problem_of_its_entry(string open)
        => Assert.Contains(DefinitionSections.Expand("model", "shop.order", Shop(open)).Problems, p => p.Pointer == "/sources/order-open" && p.Message.StartsWith("like:", StringComparison.Ordinal));

    [Fact]
    public void An_edit_of_the_other_source_does_not_change_the_one_that_is_like_it()
    {
        var payload = Shop();
        var before = Source(payload, "order-open").ToJsonString();
        Assert.Null(DefinitionSections.Edit("model", "shop.order", payload, "data-source", "order-all", flat => { flat["parameters"]!["fields"] = new JsonArray("id"); return null; }));
        Assert.Equal("""["id"]""", Source(payload, "order-all")["parameters"]!["fields"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(O(before), Source(payload, "order-open")));
    }

    [Fact]
    public void A_customers_source_stays_with_him_and_the_one_like_it_stays_the_products()
    {
        var customers = Shop(filter: """{ "state": "closed" }""");
        var upgraded = O(DefinitionMembers.Upgrade("model", "shop.order", Shop(), customers, Shop())!.PayloadJson);
        Assert.Equal("closed", (string?)Source(upgraded, "order-all")["parameters"]!["where"]!["state"]);
        Assert.True(JsonNode.DeepEquals(Source(Shop(), "order-open"), Source(upgraded, "order-open")));
    }

    [Fact]
    public void A_source_written_out_by_the_customers_version_is_no_change()
    {
        var written = SourceLikes.WrittenOut(Shop());
        Assert.False(((JsonObject)written["sources"]!["order-open"]!).ContainsKey("like"));
        Assert.Empty(DefinitionMembers.Customized("model", Shop(), written, Shop()));
        Assert.Same(written, SourceLikes.WrittenOut(written));
    }
}
