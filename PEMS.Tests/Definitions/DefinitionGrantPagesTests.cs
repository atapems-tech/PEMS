using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-805 (gap of SCRUM-591): the administration of definition grants is a page, a form and two actions over the model core.definition-grant (its rights and rules: PlatformModelsShippedTests).</summary>
public sealed class DefinitionGrantPagesTests
{
    private static JsonObject Shipped(string kind, string key)
        => (JsonObject)ShippedDefinitions.Load(kind, key)!["payload"]!;

    [Fact]
    public void The_pieces_of_the_page_fit_together()
    {
        // the list of the grants, its form and its delete, and under it who both designs and publishes
        var page = Shipped("page", "definition-grants").ToJsonString();
        foreach (var url in new[] { "/d/definition-grants-grid", "/f/definition-grant-create", "/a/definition-grant-delete", "/d/definition-sod-grid" })
            Assert.Contains($"\"{url}\"", page);
        Assert.Equal("definition-grant-create", (string)Shipped("form", "definition-grant-create")["actionKey"]!);
        Assert.Equal("core.definition-grant", (string)Shipped("action", "definition-grant-delete")["parameters"]!["model"]!);
    }

    [Fact]
    public async Task The_definition_is_chosen_from_the_ones_of_the_chosen_kind()
    {
        var form = Shipped("form", "definition-grant-create");
        Assert.Empty(FormEngine.CheckDefinition(form.Deserialize<FormDefinition>(PemsJson.Options)!));
        var field = form["fields"]!.AsArray().Single(f => (string?)f!["name"] == "definitionKey")!;
        Assert.Equal(("kind", "kind", true), ((string?)field["dependsOn"], (string?)field["dependsArg"], (bool)field["searched"]!));
        Assert.Equal("definition-keys", (string?)Shipped("data-source", (string)field["optionsFrom"]!)["provider"]);

        const string Title = """{ "fa": "سفارش", "en": "Order" }""";
        var services = new ServiceCollection().AddScoped<IDefinitionStore>(_ => new StubDefinitionStore(
            new PublishedDefinition("model", "shop.order", "core", 1, "{}", "h", Title), new PublishedDefinition("page", "shop-home", "core", 1, "{}", "h"))).BuildServiceProvider();
        async Task<List<string>> Of(string? kind) => (await new DefinitionKeyOptionsProvider(services.GetRequiredService<IServiceScopeFactory>())
            .LoadAsync(new DataSourceRequest("en", [], "hamid", new Dictionary<string, string?>(), new Dictionary<string, string?> { ["kind"] = kind }), default)).Select(o => $"{o.Value}: {o.Label}").ToList();
        Assert.Empty(await Of(null));
        Assert.Equal(["shop.order: Order (shop.order)"], await Of("model"));
        var pages = await Of("page");
        Assert.Contains("shop-home: shop-home", pages);
        Assert.Contains("shop.order: Order (shop.order)", pages);   // the page a model gives without being written
        Assert.DoesNotContain(pages, p => p.StartsWith("shop.order.create", StringComparison.Ordinal));
    }
}
