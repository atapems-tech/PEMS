using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1328: the readable sections of a model (<see cref="ModelSections"/>). TestData/model-sections.json holds one model and every definition its entries give; the converter's own test
/// (tools/unify/test_convert.py) reads the same file, so the rule of the engine and the rule of the converter stay one.
/// </summary>
public sealed class ModelSectionsTests
{
    private const string Key = "shop.order";

    private static string Here([CallerFilePath] string path = "") => path;
    private static readonly JsonObject Example = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "TestData", "model-sections.json")))!;

    private static JsonObject Model() => (JsonObject)Example["model"]!["payload"]!.DeepClone();
    private static SectionedDefinition Of(JsonObject payload, string kind, string key) => DefinitionSections.Locate(DefinitionSections.Model, Key, payload, kind, key)!;
    private static void Same(JsonNode? expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected?.ToJsonString()}\nactual   {actual?.ToJsonString()}");

    // every definition but the head, as one document by kind and key
    private static JsonObject Served(JsonObject payload)
    {
        var container = DefinitionSections.Expand(DefinitionSections.Model, Key, payload);
        Assert.Empty(container.Problems);
        return new(container.Definitions.Where(d => !d.Own).Select(d => KeyValuePair.Create(DefinitionSections.MemberSection(d.Kind) + " " + d.Key, (JsonNode?)d.Entry())));
    }

    private static string? Edit(JsonObject payload, string kind, string key, Action<JsonObject> change)
        => DefinitionSections.Edit(DefinitionSections.Model, Key, payload, kind, key, document => { change(document); return null; });

    [Fact]
    public void The_entries_give_the_pages_forms_sources_and_actions_of_the_example()
    {
        var container = DefinitionSections.Expand(DefinitionSections.Model, Key, Model());
        Assert.Empty(container.Problems);
        Assert.Empty(DefinitionSections.Unread(DefinitionSections.Model, Model()));
        var gives = (JsonObject)Example["gives"]!;
        foreach (var (name, expected) in gives)
        {
            var parts = name.Split(' ');
            var made = Assert.Single(container.Definitions, d => d.Kind == DefinitionSections.Contained[parts[0]] && d.Key == parts[1]);
            var entry = made.Entry();
            entry["at"] = made.Pointer;
            Same(expected, entry);
            Assert.True(made.Made);
        }
        Assert.Equal(gives.Count, container.Definitions.Count(d => d.Made));
        Assert.Contains(container.Definitions, d => d is { Kind: "action", Key: "shop-order-edit", Made: false });   // a member stands beside the entries
    }

    [Fact]
    public void An_edit_by_an_old_key_changes_that_definition_only()
    {
        var payload = Model();
        var before = Served(payload);
        Assert.Null(Edit(payload, "data-source", "shop-order-grid", d => d["parameters"]!["sort"] = new JsonArray("code")));
        before["sources shop-order-grid"]!["payload"]!["parameters"]!["sort"] = new JsonArray("code");
        Same(before, Served(payload));
        Assert.False(((JsonObject)payload["list"]!).ContainsKey("shop-order"));    // its definitions are members now, once each
        Assert.Null(payload["detail"]);                                            // the details page took names from the rows of the list
        Assert.NotNull(payload["form"]!["shop-order"]);
        Assert.Equal("/sources/shop-order-grid/payload", Of(payload, "data-source", "shop-order-grid").Pointer);
    }

    [Fact]
    public void A_product_upgrade_keeps_the_page_a_customer_changed_and_brings_the_rest()
    {
        var (published, shipped) = (Model(), Model());
        Assert.Null(Edit(published, "page", "shop-order", d => d["permission"] = "Shop.Mine"));
        shipped["form"]!["shop-order"]!["openIn"] = "page";
        shipped["views"]!["shop-order-board"]!["title"]!["en"] = "New board";

        var upgrade = DefinitionMembers.Upgrade(DefinitionSections.Model, Key, Model(), published, shipped)!;
        var now = (JsonObject)JsonNode.Parse(upgrade.PayloadJson)!;
        var expected = Served(shipped);
        expected["pages shop-order"]!["payload"]!["permission"] = "Shop.Mine";
        Same(expected, Served(now));
        Assert.Contains("page shop-order", upgrade.Kept);
        Assert.DoesNotContain(upgrade.Kept, k => k.StartsWith("form ", StringComparison.Ordinal));
        Assert.Equal("/p/shop-orders", (string?)now["list"]!["page"]);
    }

    [Fact]
    public void A_customer_page_written_as_a_member_wins_over_the_entry_the_product_ships_now()
    {
        // before the conversion the model held the page and its details page as one member
        JsonObject Old(string permission)
        {
            var old = Model();
            Assert.Null(Edit(old, "page", "shop-order", d => { d["permission"] = permission; d["details"] = new JsonObject { ["title"] = new JsonObject { ["fa"] = "م", ["en"] = "Mine" }, ["payload"] = new JsonObject() }; }));
            ((JsonObject)old["pages"]!).Remove("shop-order-details");
            return old;
        }
        var now = (JsonObject)JsonNode.Parse(DefinitionMembers.Upgrade(DefinitionSections.Model, Key, Old("Shop.View"), Old("Shop.Mine"), Model())!.PayloadJson)!;
        var served = Served(now);
        Assert.Equal("Shop.Mine", (string?)served["pages shop-order"]!["payload"]!["permission"]);
        Assert.Null(served["pages shop-order-details"]);   // the customer's page holds it itself (PageDetails)
        Assert.NotNull(served["sources shop-order-grid"]);
        Assert.NotNull(served["forms shop-order"]);
    }

    [Fact]
    public void A_rollback_of_one_page_brings_its_entry_back()
    {
        var edited = Model();
        Assert.Null(Edit(edited, "page", "shop-order", d => d["permission"] = "Shop.Mine"));
        var back = DefinitionMembers.WithMember(DefinitionSections.Model, Key, edited.ToJsonString(), Model().ToJsonString(), "page", "shop-order")!;
        var payload = (JsonObject)JsonNode.Parse(back)!;
        Same(Served(Model()), Served(payload));
        Assert.Equal("/list/shop-order", Of(payload, "page", "shop-order").Pointer);
    }

    [Fact]
    public void A_wrong_entry_is_told_at_its_place()
    {
        void Told(string pointer, string code, Action<JsonObject> change)
        {
            var payload = Model();
            change(payload);
            Assert.Contains(DefinitionSections.Expand(DefinitionSections.Model, Key, payload).Problems, p => p.Pointer == pointer && p.Code == code);
        }
        Told("/list/shop-order", "wrong-type", p => ((JsonObject)p["list"]!["shop-order"]!).Remove("title"));
        Told("/list/shop-order", "wrong-type", p => p["list"]!["shop-order"]!["columns"] = "code");
        Told("/list/shop-order", "wrong-type", p => p["list"]!["shop-order"]!["rows"]!["lookups"]!["unitName"] = "unitId");
        Told("/form", "wrong-type", p => p["form"] = 1);
        Told("/actions/shop-order-create/payload", "duplicate-key", p => p["actions"]!["shop-order-create"] = p["actions"]!["shop-order-edit"]!.DeepClone());
        var unread = Model();
        unread["list"]!["purpose"] = "x";
        Assert.Equal("/list/purpose", Assert.Single(DefinitionSections.Unread(DefinitionSections.Model, unread)).Pointer);
    }

    [Fact]
    public void A_menu_place_opens_the_only_page_beside_its_details_page()
    {
        var payload = Model();
        payload["menu"] = new JsonObject { ["in"] = "shop", ["order"] = 1 };
        string? Opens(string target) => (string?)JsonNode.Parse(Of(payload, "menu", "shop.order-model-menu").PayloadJson)!["items"]![0]![target];
        Assert.Equal(Key, Opens("model"));   // a list and a board: the address of the model
        payload.Remove("views");
        foreach (var other in new[] { "shop-order-late", "shop-order-mine" }) ((JsonObject)payload["list"]!).Remove(other);
        Assert.Equal("shop-order", Opens("page"));
    }
}
