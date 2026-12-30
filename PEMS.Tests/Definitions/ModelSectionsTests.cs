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

    private static (string Kind, string Key, JsonObject Payload, JsonObject Gives) Short(int at)
        => (Example["short"]![at]!["kind"]!.GetValue<string>(), Example["short"]![at]!["key"]!.GetValue<string>(), (JsonObject)Example["short"]![at]!["payload"]!.DeepClone(), (JsonObject)Example["short"]![at]!["gives"]!);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]   // SCRUM-1443: the labels a default gives
    public void A_short_member_of_any_container_gives_the_document_it_stands_for(int at)   // SCRUM-1429
    {
        var (kind, key, payload, gives) = Short(at);
        var container = DefinitionSections.Expand(kind, key, payload);
        Assert.Empty(container.Problems);
        foreach (var (name, expected) in gives)
        {
            var made = Assert.Single(container.Definitions, d => d.Made && DefinitionSections.MemberSection(d.Kind) + " " + d.Key == name);
            var entry = made.Entry();
            entry["at"] = made.Pointer;
            Same(expected, entry);
        }
        Assert.Equal(gives.Count, container.Definitions.Count(d => d.Made));
    }

    [Fact]
    public void The_columns_with_the_name_of_their_field_are_served_by_name()   // SCRUM-1429
    {
        var (kind, key, payload, _) = Short(0);
        var adopt = JsonNode.Parse(DefinitionSections.Head(kind, key, payload)!.PayloadJson)!["adopt"]!;
        Same(Example["short"]![0]!["columns"], adopt["columns"]);
    }

    [Fact]
    public void A_field_added_to_an_adopted_model_says_that_its_column_is_its_own()
    {
        var (kind, key, payload, _) = Short(0);
        var head = DefinitionSections.Head(kind, key, payload)!;
        Assert.Null(DefinitionSections.Edit(kind, key, payload, head.Kind, head.Key, document =>
        {
            ((JsonArray)document["fields"]!).Add(new JsonObject { ["slug"] = "remark", ["type"] = "text" });
            return null;
        }));
        Same(JsonNode.Parse("""["remark"]"""), payload["storage"]!["adopt"]!["own"]);
        var columns = JsonNode.Parse(DefinitionSections.Head(kind, key, payload)!.PayloadJson)!["adopt"]!["columns"];
        Same(Example["short"]![0]!["columns"], columns);   // the table has no column for it
    }

    [Fact]
    public void A_field_has_the_title_its_name_gives_and_an_edit_writes_only_what_differs()   // SCRUM-1443
    {
        var (kind, key, payload, _) = Short(2);
        var head = DefinitionSections.Head(kind, key, payload)!;
        Same(Example["short"]![2]!["fields"], JsonNode.Parse(head.PayloadJson)!["fields"]);
        string? Change(Action<JsonArray> change) => DefinitionSections.Edit(kind, key, payload, head.Kind, head.Key, document => { change((JsonArray)document["fields"]!); return null; });

        Assert.Null(Change(fields => fields[3]!["title"] = ModelFieldLines.Text("وضعیت", "Status")));   // a title that stood there stays, whatever it says
        var expected = (JsonArray)Example["short"]![2]!["payload"]!["fields"]!.DeepClone();
        expected[3]!["title"] = ModelFieldLines.Text("وضعیت", "Status");
        Same(expected, payload["fields"]);

        Assert.Null(Change(fields => { fields[0]!["title"] = ModelFieldLines.Text("حالت", "State"); fields[0]!["choices"]![0]!["title"] = ModelFieldLines.Text("نو", "New"); }));
        expected[0]!["title"] = ModelFieldLines.Text("حالت", "State");
        expected[0]!["choices"]![0]!["title"] = ModelFieldLines.Text("نو", "New");
        Same(expected, payload["fields"]);   // the others are still left to their names
    }

    [Fact]
    public void A_common_step_has_its_standard_word_and_a_written_one_wins()   // SCRUM-1534
    {
        var steps = JsonNode.Parse("""[{ "slug": "cancel" }, { "slug": "cancel", "title": { "en": "Drop", "fa": "کنار گذاشتن" } }, { "slug": "weigh" }]""")!.AsArray();
        StandardTexts.WriteStates(steps);
        Same(ModelFieldLines.Text("لغو", "Cancel"), steps[0]!["title"]);
        Assert.Equal("Drop", (string?)steps[1]!["title"]!["en"]);
        Assert.Null(steps[2]!["title"]);   // the definition check asks for it
    }

    [Fact]
    public void An_adopted_table_lists_the_system_fields_it_keeps_and_the_long_form_means_the_same()   // SCRUM-1534
    {
        static JsonObject Model(string system) => (JsonObject)JsonNode.Parse("""{ "storage": { "adopt": { "system": """ + system + " } } }")!;
        const string whole = """{ "created-at": "CreatedDate", "created-by": null, "is-active": "IsActive", "updated-at": null, "updated-by": null }""";
        var adopt = (JsonObject)Model("""["is-active", "created-at"]""")["storage"]!["adopt"]!;
        AdoptedColumns.WriteSystem(adopt);
        Same(JsonNode.Parse(whole), adopt["system"]);
        Assert.Empty(ReadOnlyParts.Changed("model", Model(whole), Model("""["created-at", "is-active"]"""), platform: false));
        Assert.Single(ReadOnlyParts.Changed("model", Model(whole), Model("""["created-at"]"""), platform: false));

        var unknown = (JsonObject)Model("""["made-by"]""")["storage"]!["adopt"]!;
        AdoptedColumns.WriteSystem(unknown);
        Assert.True(unknown["system"]!.AsObject().ContainsKey("made-by"));   // the definition check refuses it
    }

    [Fact]
    public void The_standard_text_of_a_name_does_not_depend_on_its_spelling()   // SCRUM-1443
    {
        Same(ModelFieldLines.Text("وضعیت", "Status"), StandardTexts.Of("status"));
        foreach (var (name, same) in new[] { ("statusText", "status"), ("project-id", "project"), ("title-fa", "titleFa"), ("sort_order", "sortOrder") })
            Same(StandardTexts.Of(same), StandardTexts.Of(name));
        foreach (var name in new[] { "caliber", "Id", "", null }) Assert.Null(StandardTexts.Of(name));
        foreach (var name in new[] { "status", "titleFa", "equipment", "sortOrder" })   // the grid heads a column with the same text
        {
            var header = PEMS.UI.Abstractions.DefaultTexts.ColumnHeader(name, null)!.Texts;
            Same(ModelFieldLines.Text(header["fa"], header["en"]), StandardTexts.Of(name));
        }
    }

    [Fact]
    public void An_edit_of_a_short_member_writes_it_out_in_its_place_and_leaves_the_others()   // SCRUM-1429
    {
        var (kind, key, payload, _) = Short(1);
        string? Change(string of, string name, Action<JsonObject> change) => DefinitionSections.Edit(kind, key, payload, of, name, document => { change(document); return null; });
        Assert.Null(Change("form", "item-close", d => d["columns"] = 1));
        Assert.Equal(1, payload["forms"]!["item-close"]!["payload"]!["columns"]!.GetValue<int>());
        Assert.NotNull(payload["actions"]!["item-close"]!["payload"]);   // what the form saves with stands beside it now
        Assert.Null(payload["actions"]!["item-print"]!["payload"]);      // the others stay short
        Assert.Null(Change("page", "item-details", d => d["permission"] = "Shop.Edit"));
        Assert.Equal(["item-close", "item-print"], ((JsonObject)payload["actions"]!).Select(a => a.Key).Order());
        Assert.Empty(DefinitionSections.Expand(kind, key, payload).Problems);
    }

    [Fact]
    public void A_customer_keeps_a_changed_member_when_the_product_starts_to_write_it_short()   // SCRUM-1429
    {
        var (kind, key, now, _) = Short(1);
        var before = PEMS.Tests.TestSupport.ShippedDefinitions.Lengthened(kind, key, (JsonObject)now.DeepClone());
        var customer = (JsonObject)before.DeepClone();
        customer["forms"]!["item-close"]!["payload"]!["columns"] = 1;
        var upgraded = (JsonObject)JsonNode.Parse(DefinitionMembers.Upgrade(kind, key, before, customer, now)!.PayloadJson)!;
        Assert.Empty(DefinitionSections.Expand(kind, key, upgraded).Problems);
        Assert.Equal(1, upgraded["forms"]!["item-close"]!["payload"]!["columns"]!.GetValue<int>());
        Assert.Null(upgraded["pages"]!["item-details"]!["payload"]);

        customer = (JsonObject)now.DeepClone();   // the customer edits the short form itself, and takes the print action away
        customer["forms"]!["item-close"]!["columns"] = 1;
        customer.Remove("actions");   // it was the only one there
        upgraded = (JsonObject)JsonNode.Parse(DefinitionMembers.Upgrade(kind, key, now, customer, now)!.PayloadJson)!;
        Same(customer, upgraded);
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
        Told("/list/shop-order", "wrong-type", p => p["list"]!["shop-order"]!["title"] = "Orders");
        Told("/list/shop-order", "wrong-type", p => p["list"]!["shop-order"]!["columns"] = "code");
        Told("/list/shop-order", "wrong-type", p => p["list"]!["shop-order"]!["rows"]!["lookups"]!["unitName"] = "unitId");
        Told("/form", "wrong-type", p => p["form"] = 1);
        Told("/actions/shop-order-create/payload", "duplicate-key", p => p["actions"]!["shop-order-create"] = p["actions"]!["shop-order-edit"]!.DeepClone());
        var unread = Model();
        unread["list"]!["purpose"] = "x";
        Assert.Equal("/list/purpose", Assert.Single(DefinitionSections.Unread(DefinitionSections.Model, unread)).Pointer);
    }

    [Fact]
    public void The_parts_of_a_details_page_stand_after_its_record()
    {
        var model = (JsonObject)JsonNode.Parse("""
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text" } ],
              "detail": { "shop-order-details": { "record": [ "code" ],
                "parts": { "content": [ { "id": "note", "component": "content-blocks" } ], "side": [ { "id": "more", "component": "content-blocks" } ] } } } }
            """)!;
        var page = JsonNode.Parse(ModelSections.Read(model, []).Single(d => d.Kind == "page").PayloadJson)!;
        string Ids(string region) => string.Join(",", ((JsonArray)page["regions"]![region]!).Select(p => (string?)p!["id"]));
        Assert.Equal(("record,actions,note", "more"), (Ids("content"), Ids("side")));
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
