using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1446: a grant of several permissions gives the same rights as one grant of each (tools/unify/test_grant_shapes.py holds the same cases).</summary>
public class GrantShapesTests
{
    private static JsonObject Module(string grants) => (JsonObject)JsonNode.Parse($$"""
        { "module": { "slug": "shop" }, "permissions": { "shop-access": { "version": 1, "title": { "en": "Shop", "fa": "فروشگاه" }, "payload": { "module": "Shop", "grants": {{grants}} } } } }
        """)!;

    private static JsonNode GrantsOf(JsonObject module) => module["permissions"]!["shop-access"]!["payload"]!["grants"]!;

    private const string Short = """[ { "roles": [ "Shop.Keeper" ], "permissions": [ "shop.order.read", "shop.order.write" ], "keepActive": true }, { "permission": "shop.order.delete", "roles": [ "Shop.Manager" ] } ]""";

    private const string Long = """
        [ { "permission": "shop.order.read", "roles": [ "Shop.Keeper" ], "keepActive": true }, { "permission": "shop.order.write", "roles": [ "Shop.Keeper" ], "keepActive": true },
          { "permission": "shop.order.delete", "roles": [ "Shop.Manager" ] } ]
        """;

    [Fact]
    public void A_container_gives_one_grant_of_each_permission()
    {
        var payload = Module(Short);
        var set = DefinitionSections.Expand("module", "shop", payload).Definitions.Single(d => d.Kind == "permission-set");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Long), JsonNode.Parse(set.PayloadJson)!["grants"]), set.PayloadJson);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Short), GrantsOf(payload)));   // the stored sections are not changed
    }

    [Theory]
    [InlineData(Long)]
    [InlineData("[]")]
    [InlineData("""[ { "roles": [ "Shop.Keeper" ] }, "x" ]""")]
    public void Grants_of_one_permission_stay_as_they_are(string grants)
    {
        var payload = Module(grants);
        Assert.Same(payload, GrantShapes.Whole(payload));
    }
}
