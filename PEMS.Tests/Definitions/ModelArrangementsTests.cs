using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1424: the lists, forms and detail pages at the slug addresses of a model, written in the model itself (<see cref="ModelArrangements"/>). TestData/model-arrangements.json holds one model
/// and every screen and action its entries give; the converter's own test (tools/unify/test_arrangements.py) reads the same file, so the rule of the engine and the rule of the converter stay one.
/// </summary>
public sealed class ModelArrangementsTests
{
    private const string Key = "shop.order", Kind = DefinitionSections.Model;

    private static string Here([CallerFilePath] string path = "") => path;
    private static readonly JsonObject Example = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "TestData", "model-arrangements.json")))!;

    private static JsonObject Model() => (JsonObject)Example["model"]!["payload"]!.DeepClone();
    private static SectionedDefinition Of(JsonObject payload, string kind, string key) => DefinitionSections.Locate(Kind, Key, payload, kind, key)!;
    private static void Same(JsonNode? expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected?.ToJsonString()}\nactual   {actual?.ToJsonString()}");

    // every screen and action, as one document by kind and key
    private static JsonObject Served(JsonObject payload)
    {
        var container = DefinitionSections.Expand(Kind, Key, payload);
        Assert.Empty(container.Problems);
        return new(container.Definitions.Where(d => d.Kind is "screen" or "action").Select(d => KeyValuePair.Create((d.Kind == "action" ? "actions" : d.Kind) + " " + d.Key, (JsonNode?)d.Entry())));
    }

    private static string? Edit(JsonObject payload, string kind, string key, Action<JsonObject> change)
        => DefinitionSections.Edit(Kind, Key, payload, kind, key, document => { change(document); return null; });

    [Fact]
    public void The_entries_give_the_screens_and_actions_of_the_example()
    {
        var container = DefinitionSections.Expand(Kind, Key, Model());
        Assert.Empty(container.Problems);
        Assert.Empty(DefinitionSections.Unread(Kind, Model()));
        var gives = (JsonObject)Example["gives"]!;
        foreach (var (name, expected) in gives)
        {
            var parts = name.Split(' ');
            var made = Assert.Single(container.Definitions, d => d.Kind == (parts[0] == "actions" ? "action" : parts[0]) && d.Key == parts[1]);
            var entry = made.Entry();
            entry["at"] = made.Pointer;
            Same(expected, entry);
            Assert.True(made.Made);
        }
        Assert.Equal(gives.Count, container.Definitions.Count(d => d.Made));   // no entry is read as a page or a form too
    }

    [Fact]
    public void An_edit_by_the_key_of_a_screen_changes_that_screen_in_its_entry()
    {
        var payload = Model();
        var before = Served(payload);
        Assert.Null(Edit(payload, "screen", "shop.order.form", d => d["afterSave"] = "detail"));
        before["screen shop.order.form"]!["payload"]!["afterSave"] = "detail";
        Same(before, Served(payload));
        Assert.Equal("/form/shop.order.form", Of(payload, "screen", "shop.order.form").Pointer);
        Assert.Equal("/actions/shop.order.create/payload", Of(payload, "action", "shop.order.create").Pointer);   // what its button saved with stands beside it now

        // a second edit, and one of the action the entry gave
        Assert.Null(Edit(payload, "screen", "shop.order.form", d => d["afterSave"] = "list"));
        Assert.Null(Edit(payload, "action", "shop.order.receive", d => d["permission"] = "Shop.Mine"));
        before["screen shop.order.form"]!["payload"]!["afterSave"] = "list";
        before["actions shop.order.receive"]!["payload"]!["permission"] = "Shop.Mine";
        Same(before, Served(payload));
    }

    [Fact]
    public void A_product_upgrade_and_a_rollback_treat_a_changed_screen_as_one_part()
    {
        var (published, shipped) = (Model(), Model());
        Assert.Null(Edit(published, "screen", "shop.order.short", d => d["sort"] = "-due"));
        shipped["list"]!["shop.order.list"]!["width"] = 140;

        var upgrade = DefinitionMembers.Upgrade(Kind, Key, Model(), published, shipped)!;
        var expected = Served(shipped);
        expected["screen shop.order.short"]!["payload"]!["sort"] = "-due";
        Same(expected, Served((JsonObject)JsonNode.Parse(upgrade.PayloadJson)!));
        Assert.Contains("screen shop.order.short", upgrade.Kept);

        var back = DefinitionMembers.WithMember(Kind, Key, published.ToJsonString(), Model().ToJsonString(), "screen", "shop.order.short")!;
        Same(Served(Model()), Served((JsonObject)JsonNode.Parse(back)!));
    }

    [Fact]
    public void A_screen_a_customer_changed_in_its_own_row_moves_into_the_entry()
    {
        var mine = Of(Model(), "screen", "shop.order.short") with { Pointer = "", TitleJson = """{"fa":"مال من","en":"Mine"}""" };
        var document = (JsonObject)JsonNode.Parse(mine.PayloadJson)!;
        document["openLabel"] = new JsonObject { ["fa"] = "ببین", ["en"] = "See" };
        var payload = Model();
        Assert.Null(MovedMembers.Put(Kind, Key, payload, Model(), mine with { PayloadJson = document.ToJsonString() }));
        var now = Of(payload, "screen", "shop.order.short");
        Same(document, JsonNode.Parse(now.PayloadJson));
        Assert.Contains("Mine", now.TitleJson!, StringComparison.Ordinal);
    }

    [Fact]
    public void An_entry_without_a_title_has_that_of_the_model()   // SCRUM-1499
    {
        var payload = Model();
        var list = payload["list"]!["shop.order.list"]!.AsObject();
        list.Remove("title");
        list.Remove("description");
        var screen = Of(payload, "screen", "shop.order.list");
        Assert.Equal(("model", "model"), screen.TextsIn("model", "about"));
        list["title"] = "Orders";
        Assert.Equal("/list/shop.order.list", Assert.Single(DefinitionSections.Expand(Kind, Key, payload).Problems).Pointer);
    }

    [Fact]
    public void A_menu_place_still_opens_the_model_and_a_wrong_entry_is_told_at_its_place()
    {
        Assert.Equal(Key, (string?)JsonNode.Parse(Of(Model(), "menu", "shop.order-model-menu").PayloadJson)!["items"]![0]!["model"]);

        var wrong = Model();
        wrong["list"]!["shop.order.list"]!["columns"] = "code";
        wrong["detail"]!["shop.order.detail"]!["title"] = "Order";
        Assert.Equal(new[] { "/detail/shop.order.detail", "/list/shop.order.list" }, DefinitionSections.Expand(Kind, Key, wrong).Problems.Select(p => p.Pointer).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_line_changes_the_column_or_the_field_the_model_derives()
    {
        var made = JsonNode.Parse("""{ "args": { "columns": [ { "key": "code", "header": { "en": "Code" } }, { "key": "supplier_label", "header": { "en": "Supplier" } } ] } }""")!.AsObject();
        var arrangement = ScreenArrangement.From(JsonNode.Parse(Of(Model(), "screen", "shop.order.short").PayloadJson)!.AsObject());
        Assert.Equal(new[] { "code", "supplier" }, arrangement.Fields);
        var columns = arrangement.Dress(made)["args"]!["columns"]!.AsArray();
        Assert.Equal("Code", (string?)columns[0]!["header"]!["en"]);
        Assert.Equal(("From", (int?)180), ((string?)columns[1]!["header"]!["en"], (int?)columns[1]!["width"]));   // the text of a lookup takes the line of the lookup

        var form = JsonNode.Parse("""{ "columns": 2, "fields": [ { "name": "code" }, { "name": "note", "label": { "en": "Note" } } ] }""")!.AsObject();
        ScreenArrangement.From(JsonNode.Parse(Of(Model(), "screen", "shop.order.arranged").PayloadJson)!.AsObject()).Dress(form);
        Assert.Equal("Remark", (string?)form["fields"]![1]!["label"]!["en"]);
    }

    [Fact]
    public void Every_shipped_entry_of_a_model_under_its_own_key_gives_one_screen()
    {
        var entries = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, Kind, "core"), "*.json"))
        {
            var key = Path.GetFileNameWithoutExtension(file);
            var payload = ShippedDefinitions.ContainerPayload(Kind, key);
            var container = DefinitionSections.Expand(Kind, key, payload);
            Assert.True(container.Problems.Count == 0, key + ": " + string.Join(", ", container.Problems.Select(p => p.Pointer + " " + p.Message)));
            var own = new[] { "list", "form", "detail" }.SelectMany(s => ModelSections.Entries(payload[s]).Select(e => DefinitionSections.PlaceOf(s, e.Key))).Where(p => ModelArrangements.Is(payload, p)).ToList();
            Assert.Equal(own.Order(StringComparer.Ordinal), container.Definitions.Where(d => d.Kind == "screen").Select(d => d.Pointer).Order(StringComparer.Ordinal));
            entries += own.Count;
        }
        Assert.True(entries > 100, $"{entries} entries");
    }
}
