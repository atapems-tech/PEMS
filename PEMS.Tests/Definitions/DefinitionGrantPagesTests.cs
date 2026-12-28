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
        // the list of the grants, its form and its delete, and under it who both designs and publishes
        var page = Shipped("page", "definition-grants").ToJsonString();
        foreach (var url in new[] { "/d/definition-grants-grid", "/f/definition-grant-create", "/a/definition-grant-delete", "/d/definition-sod-grid" })
            Assert.Contains($"\"{url}\"", page);
        Assert.Equal("definition-grant-create", (string)Shipped("form", "definition-grant-create")["actionKey"]!);
        Assert.Equal("core.definition-grant", (string)Shipped("action", "definition-grant-delete")["parameters"]!["recordType"]!);
    }
}
