using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: the rows a module ships once and the customer keeps after that have a list with a form, under the right of their module, and a link to it.</summary>
public sealed class ReferenceListsShippedTests
{
    [Theory]
    [InlineData("failure-causes", "maintenance.failure-cause", "maintenance-master-data", "MaintenanceMasterData.View", "MaintenanceMasterData.Edit")]
    [InlineData("failure-mechanisms", "maintenance.failure-mechanism", "maintenance-master-data", "MaintenanceMasterData.View", "MaintenanceMasterData.Edit")]
    [InlineData("failure-effects", "maintenance.failure-effect", "maintenance-master-data", "MaintenanceMasterData.View", "MaintenanceMasterData.Edit")]
    [InlineData("failure-consequences", "maintenance.failure-consequence", "maintenance-master-data", "MaintenanceMasterData.View", "MaintenanceMasterData.Edit")]
    [InlineData("maintenance-roles", "maintenance.role", "maintenance-master-data", "Crew.View", "MaintenanceMasterData.Edit")]
    [InlineData("pc-admin-technical-classes", "part-catalogue.technical-class", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("pc-admin-commodity-groups", "part-catalogue.commodity-group", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("pc-admin-product-families", "part-catalogue.product-family", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("pc-admin-suppliers", "part-catalogue.supplier", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("pc-admin-type-designations", "part-catalogue.type-designation", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("pc-admin-planning-methods", "part-catalogue.planning-method", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("pc-admin-stock-grades", "part-catalogue.stock-grade", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("pc-admin-currencies", "part-catalogue.currency", "pc-admin", "PartCatalogue.Admin", "PartCatalogue.Admin")]
    [InlineData("qc-disciplines", "quality.discipline", "qc", "quality.settings.write", "quality.settings.write")]
    public void A_list_of_the_module_is_kept_under_its_right(string page, string model, string from, string read, string edit)
    {
        Assert.Contains($"\"/p/{page}\"", ShippedDefinitions.Payload("page", from).ToJsonString());
        Assert.Equal(read, (string?)ShippedDefinitions.Payload("page", page)["permission"]);
        Assert.NotNull(ShippedDefinitions.Payload("form", page)["fields"]);
        foreach (var action in new[] { "edit", "toggle" })
        {
            var save = ShippedDefinitions.Payload("action", $"{page}-{action}");
            Assert.Equal((model, edit), ((string?)(save["parameters"]!["model"] ?? save["parameters"]!["steps"]?[0]!["parameters"]!["model"]), (string?)(save["permission"] ?? save["parameters"]!["permission"])));
        }
    }

    [Theory]
    [InlineData("pc-admin-manufacturers-create")]
    [InlineData("pc-admin-manufacturers-edit")]
    [InlineData("pc-admin-suppliers-create")]
    [InlineData("pc-admin-suppliers-edit")]
    public void The_compared_name_follows_the_name(string action)
    {
        var save = ShippedDefinitions.Payload("action", action);
        var step = Assert.Single(save["parameters"]!["steps"]!.AsArray())!;
        Assert.Equal("PartCatalogue.Admin", (string?)save["permission"]);
        Assert.Equal(("field:name", "normalized-name"), ((string?)step["values"]!["compared"], (string?)step["parameters"]!["map"]!["compared"]));
    }
}
