using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302: the derived active switch m.x.toggle of a model, offered when a list screen names it. Synthetic data only.</summary>
public sealed class ModelToggleTests
{
    private const string Item = """
        { "fields": [ { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private static PublishedDefinition Model(string payload) => new(SlugKinds.Model, "shop.item", "core", 1, payload, "h-" + payload.Length, """{ "fa": "کالا", "en": "Item" }""");
    private static readonly PublishedDefinition List = new(SlugKinds.Screen, "shop.item.list", "core", 1, """{ "purpose": "list", "buttons": ["open", "edit", "toggle"] }""", "s1");

    [Fact]
    public async Task A_list_screen_that_names_the_switch_gets_the_derived_toggle()
    {
        var store = new DerivedModelStore(new Store(Model(Item), List));
        var action = JsonNode.Parse((await store.GetPublishedAsync("action", "shop.item.toggle"))!.PayloadJson)!;
        Assert.Equal(("record.toggle", "shop.item.write", "shop.item"), ((string?)action["handler"], (string?)action["permission"], (string?)action["parameters"]!["recordType"]));
        var args = JsonNode.Parse((await store.GetPublishedAsync("page", "shop.item"))!.PayloadJson)!["args"]!;
        var toggle = args["columns"]!.AsArray().Single(c => (string?)c!["key"] == "_actions")!["actions"]!.AsArray().Single(a => (string?)a!["key"] == "toggle")!;
        Assert.Equal(("/a/shop.item.toggle", "post", "shop.item.write"), ((string?)toggle["url"], (string?)toggle["method"], (string?)toggle["permission"]));
    }

    [Fact]
    public async Task No_switch_is_derived_unless_named_nor_for_a_system_model()
    {
        Assert.Null(await new DerivedModelStore(new Store(Model(Item))).GetPublishedAsync("action", "shop.item.toggle"));
        Assert.False(ScreenArrangement.None.Offers(ModelDefaults.ToggleSuffix));
        var system = Item.Replace("{ \"fields\"", "{ \"system\": true, \"fields\"", StringComparison.Ordinal);
        Assert.Null(await new DerivedModelStore(new Store(Model(system), List)).GetPublishedAsync("action", "shop.item.toggle"));
    }

    [Fact]
    public void The_switch_uses_the_edit_right()
    {
        var split = Item.Replace("{ \"fields\"", "{ \"rights\": [\"edit\"], \"fields\"", StringComparison.Ordinal);
        var info = ModelInfo.From(Model(split))!;
        Assert.Equal("shop.item.edit", (string?)ModelDefaults.ToggleAction(info)["permission"]);
    }
}
