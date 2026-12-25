using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

public sealed class ProductionCreateDefinitionsTests
{
    [Fact]
    public void Work_center_form_takes_as_many_characters_as_the_columns_hold()
    {
        using var db = PemsDbContextFactory.CreateInMemory("production-create-model");
        var columns = db.Model.FindEntityType(typeof(ProductionWorkCenter))!;
        var fields = Payload("form", "production-work-center-create")["fields"]!.AsArray();
        int? Limit(string field) => (int?)fields.Single(f => (string?)f!["name"] == field)!["maxLength"];
        Assert.Equal<(int?, int?)>((30, 150), (Limit("code"), Limit("name")));
        Assert.Equal((columns.FindProperty("Code")!.GetMaxLength(), columns.FindProperty("Name")!.GetMaxLength()), (Limit("code"), Limit("name")));
    }

    private static JsonObject Payload(string kind, string key)
    {
        return PEMS.Tests.TestSupport.ShippedDefinitions.Payload(kind, key);   // SCRUM-1313: its own file or its container
    }
}
