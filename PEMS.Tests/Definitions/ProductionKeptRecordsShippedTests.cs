using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: what production is made of (products, work centers, recipes, targets, stops) is added, corrected and switched off under the rights of the module. No database.</summary>
public sealed class ProductionKeptRecordsShippedTests
{
    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);
    private static string Text(string kind, string key) => ShippedDefinitions.Payload(kind, key).ToJsonString();
    private static string? Gate(string action) => (string?)Action(action)["parameters"]!["gate"];

    private static string? RightOf(string model, string gate) => (string?)ShippedDefinitions.Payload("model", model)["gates"]![gate]!["permission"];

    [Theory]
    [InlineData("production.product", "production-product", "production-products")]
    [InlineData("production.work-center", "production-work-center", "production-work-centers")]
    [InlineData("production.recipe", "production-recipe", "production-recipes")]
    [InlineData("production.target", "production-target", "production-targets")]
    public void A_record_is_added_with_the_right_to_create_and_corrected_or_switched_off_with_the_right_to_edit(string model, string form, string page)
    {
        Assert.Equal(("create", "edit", "edit"), (Gate(form + "-create"), Gate(form + "-edit"), Gate(page + "-toggle")));
        Assert.Equal(("Production.Create", "Production.Edit"), (RightOf(model, "create"), RightOf(model, "edit")));
        var list = Text("page", page);
        Assert.Contains($"\"/f/{form}/{{id}}\"", list);
        Assert.Contains($"\"/a/{page}-toggle\"", list);
        Assert.Contains("\"isActive\"", Text("data-source", page == "production-targets" ? "production-targets-grid" : page == "production-work-centers" ? "production-work-centers-list" : page).Replace("is-active", "isActive"));
    }

    [Theory]
    [InlineData("production-recipe", "productCode")]
    [InlineData("production-recipe-add-item", "componentCode")]
    [InlineData("production-recipe-item", "componentCode")]
    public void A_material_of_a_recipe_is_found_in_the_materials_and_its_unit_among_the_units(string form, string code)
    {
        var fields = ShippedDefinitions.Payload("form", form)["fields"]!.AsArray();
        var typed = Assert.Single(fields, f => (string?)f!["name"] == code)!;
        Assert.StartsWith("/d/production-material-search?", (string?)typed["suggest"]!["source"]);
        Assert.Equal("code", (string?)typed["suggest"]!["fill"]![code]);
        Assert.Contains(fields, f => (string?)f!["optionsFrom"] == "production-unit-codes");
    }

    [Fact]
    public void A_component_is_a_raw_material_unless_another_type_is_chosen()
    {
        var type = Assert.Single(ShippedDefinitions.Payload("model", "production.recipe-item")["fields"]!.AsArray(), f => (string?)f!["slug"] == "item-type")!;
        Assert.Contains(type["choices"]!.AsArray(), c => (string?)c!["value"] == (string?)type["default"]);
    }

    [Fact]
    public void A_stop_is_recorded_on_its_run_and_closed_with_the_same_right()
    {
        Assert.Contains("def:production-run-downtime", Text("page", "production-run-details"));
        Assert.Contains("/f/production-run-record-stop?", Text("page", "production-run-details"));
        foreach (var key in new[] { "production-run-record-stop", "production-run-close-stop" })
        {
            var save = Action(key);
            Assert.Equal("Production.Create", (string?)save["permission"]);
            Assert.Equal("create", (string?)save["parameters"]!["steps"]!.AsArray()[^1]!["parameters"]!["gate"]);
        }
        Assert.Contains("isEmpty(row.endTime)", Text("component", "production-run-downtime"));
    }
}
