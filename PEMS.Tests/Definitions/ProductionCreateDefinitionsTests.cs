using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

public sealed class ProductionCreateDefinitionsTests
{
    [Fact]
    public void Work_center_form_takes_as_many_characters_as_the_columns_hold()
    {
        var fields = Payload("form", "production-work-center-create")["fields"]!.AsArray();
        int? Limit(string field) => (int?)fields.Single(f => (string?)f!["name"] == field)!["maxLength"];
        Assert.Equal<(int?, int?)>((30, 150), (Limit("code"), Limit("name")));   // nvarchar(30) and nvarchar(150) of ProductionWorkCenters
    }

    private static JsonObject Payload(string kind, string key)
    {
        return PEMS.Tests.TestSupport.ShippedDefinitions.Payload(kind, key);   // SCRUM-1313: its own file or its container
    }
}
