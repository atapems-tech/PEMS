using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-805 (gap of SCRUM-591): the administration of definition grants is a page, a form and two actions over the model core.definition-grant (its rights and rules: PlatformModelsShippedTests).</summary>
public sealed class DefinitionGrantPagesTests
{
    private static JsonObject Shipped(string kind, string key)
        => (JsonObject)PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key)!["payload"]!;

    [Fact]
    public void The_pieces_of_the_page_fit_together()
    {
        var page = Shipped("page", "definition-grants")["args"]!.AsObject();
        Assert.Equal("/d/definition-grants-grid", (string)page["url"]!);
        Assert.Equal("/f/definition-grant-create", (string)page["newUrl"]!);
        var remove = page["columns"]!.AsArray().Select(c => c!["actions"]).OfType<JsonArray>().SelectMany(a => a).Single()!;
        Assert.Equal("/a/definition-grant-delete", (string)remove["url"]!);
        Assert.Equal("definition-grant-create", (string)Shipped("form", "definition-grant-create")["actionKey"]!);
        Assert.Equal("core.definition-grant", (string)Shipped("action", "definition-grant-delete")["parameters"]!["recordType"]!);
    }
}
