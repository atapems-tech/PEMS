using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1313 (four kinds, sectioned; docs/guidelines/14-four-kinds-structure.md): a container (model, flow, screen, module) gives every old definition its member sections hold under its
/// old kind and key with its payload unchanged, and its head (the old document it was made from, by <c>origin</c> and the mapping table); missing sections are defaults; a key held twice
/// is a start problem; the loader, the seeder and the shipped-file reader serve them by the old address.
/// </summary>
public sealed class DefinitionSectionsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sections-" + Guid.NewGuid());

    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();

    private static void Same(string expected, string actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), $"expected {expected}\nactual   {actual}");

    private static JsonObject Entry(string payload, string en = "Old", string fa = "قدیمی")
        => new() { ["version"] = 1, ["title"] = new JsonObject { ["en"] = en, ["fa"] = fa }, ["payload"] = JsonNode.Parse(payload) };

    // ---- DefinitionSections: each mapping ----

    [Fact]
    public void Every_member_section_gives_its_old_kind_under_the_old_key_with_the_payload_unchanged()
    {
        var payload = new JsonObject();
        var expected = new Dictionary<string, (string Kind, string Payload)>
        {
            ["pages"] = ("page", "{\"layout\":\"list-page\",\"route\":\"/p/a\"}"), ["forms"] = ("form", "{\"id\":\"f\",\"fields\":[]}"),
            ["sources"] = ("data-source", "{\"kind\":\"provider\",\"provider\":\"x\"}"), ["actions"] = ("action", "{\"kind\":\"handler\",\"handler\":\"y\"}"),
            ["permissions"] = ("permission-set", "{\"module\":\"M\",\"permissions\":[]}"),
            ["routes"] = ("route", "{\"routes\":[]}"), ["seed"] = ("reference-data", "{\"lists\":[]}"),
        };
        foreach (var (section, (_, json)) in expected)
            payload[section] = new JsonObject { ["old-" + section] = Entry(json) };

        var container = DefinitionSections.Expand("module", "m", payload);

        Assert.Empty(container.Problems);
        Assert.Equal(7, container.Definitions.Count);   // no module section: the container gives no module of its own
        foreach (var (section, (kind, json)) in expected)
        {
            var held = Assert.Single(container.Definitions, d => d.Key == "old-" + section);
            Assert.Equal(kind, held.Kind);
            Same(json, held.PayloadJson);
            Same("{\"en\":\"Old\",\"fa\":\"قدیمی\"}", held.TitleJson!);
            Assert.False(held.Own);
            Assert.Equal($"/{section}/old-{section}/payload", held.Pointer);
        }
    }

    [Fact]
    public void A_held_definition_keeps_its_description_version_and_own_app_key()
    {
        var entry = Entry("{\"routes\":[]}");
        entry["description"] = new JsonObject { ["en"] = "Why", ["fa"] = "چرا" };
        entry["version"] = 3;
        entry["appKey"] = "other";
        var held = Assert.Single(DefinitionSections.Expand("module", "core", new JsonObject { ["routes"] = new JsonObject { ["r"] = entry } }).Definitions);
        Same("{\"en\":\"Why\",\"fa\":\"چرا\"}", held.DescriptionJson!);
        Assert.Equal((3, "other"), (held.Version, held.AppKey));
    }

    [Fact]
    public void A_model_head_gives_back_the_old_model_by_its_origin()
    {
        var payload = O("""
            { "model": { "module": "shop", "slug": "order", "titleField": "badge", "workflow": "approval", "legacy": { "entity": "Order" },
                         "origin": { "kind": "model", "key": "shop.order", "props": [ "fields", "titleField", "legacy", "workflow", "indexes", "rules", "unique", "rights", "rowAccess" ] } },
              "storage": { "indexes": [ { "fields": [ "badge" ] } ] },
              "fields": [ { "slug": "badge", "type": "text" } ],
              "rules": { "validation": [ { "when": "x" } ], "unique": [ [ "badge" ] ] },
              "access": { "rights": { "create": [ "Shop.Clerk" ] }, "rowAccess": [ { "roles": [ "Shop.Clerk" ] } ] },
              "pages": {} }
            """);

        var own = DefinitionSections.Head("model", "shop.order", payload);

        Assert.Equal(("model", "shop.order", true), (own!.Kind, own.Key, own.Own));
        Same("""
            { "titleField": "badge", "workflow": "approval", "legacy": { "entity": "Order" }, "indexes": [ { "fields": [ "badge" ] } ], "fields": [ { "slug": "badge", "type": "text" } ],
              "rules": [ { "when": "x" } ], "unique": [ [ "badge" ] ], "rights": { "create": [ "Shop.Clerk" ] }, "rowAccess": [ { "roles": [ "Shop.Clerk" ] } ] }
            """, own.PayloadJson);
    }

    [Fact]
    public void A_record_type_moved_as_it_is_answers_as_a_record_type_under_its_old_key_without_the_added_legacy()
    {
        var payload = O("""
            { "model": { "module": "supply", "slug": "avl-entry", "titleField": "Name", "legacy": { "recordType": "avl-entry" },
                         "origin": { "kind": "record-type", "key": "avl-entry", "props": [ "titleField", "fields", "permissions", "listPage", "unique", "rules", "rowAccess", "defaults" ] } },
              "fields": [ { "name": "Name", "type": "text" } ],
              "access": { "permissions": { "read": [ "Supply.View" ] }, "rowAccess": [ { "roles": [ "Supply.Clerk" ] } ] },
              "rules": { "unique": [ [ "Name" ] ], "validation": [ { "rule": "r" } ] }, "list": { "page": "/p/avl" }, "defaults": { "Name": "x" } }
            """);

        var own = DefinitionSections.Head("model", "supply.avl-entry", payload);

        Assert.Equal(("record-type", "avl-entry"), (own!.Kind, own.Key));
        Same("""
            { "titleField": "Name", "fields": [ { "name": "Name", "type": "text" } ], "permissions": { "read": [ "Supply.View" ] }, "rowAccess": [ { "roles": [ "Supply.Clerk" ] } ],
              "unique": [ [ "Name" ] ], "rules": [ { "rule": "r" } ], "listPage": "/p/avl", "defaults": { "Name": "x" } }
            """, own.PayloadJson);
    }

    [Fact]
    public void A_record_workflow_answers_under_its_old_key_with_its_stages_and_without_the_added_stage_map()
    {
        var payload = O("""
            { "flow": { "module": "Erm", "context": "Approval", "name": "Committee approval", "origin": { "kind": "workflow", "key": "erm-approval", "props": [ "module", "context", "name", "stages", "transitions" ] } },
              "statuses": [ { "key": "draft", "order": 1 } ], "transitions": [ { "from": null, "to": "draft", "action": "Start" } ],
              "legacy": { "workflow": "erm-approval", "stages": { "draft": "draft" } } }
            """);

        var own = DefinitionSections.Head("flow", "erm.erm-approval", payload);

        Assert.Equal(("workflow", "erm-approval"), (own!.Kind, own.Key));
        Same("""
            { "module": "Erm", "context": "Approval", "name": "Committee approval", "stages": [ { "key": "draft", "order": 1 } ], "transitions": [ { "from": null, "to": "draft", "action": "Start" } ] }
            """, own.PayloadJson);
    }

    [Fact]
    public void A_model_flow_answers_under_its_key_with_its_statuses_and_legacy()
    {
        var payload = O("""
            { "flow": { "slug": "assessment", "model": "assessment", "origin": { "kind": "workflow", "key": "maturity.assessment", "props": [ "slug", "model", "statuses", "transitions", "legacy" ] } },
              "statuses": [ { "slug": "draft", "initial": true } ], "transitions": [ { "slug": "send", "from": [ "draft" ], "to": "draft" } ],
              "legacy": { "workflow": "maturity-assessment", "stages": { "a": "draft" } } }
            """);

        var own = DefinitionSections.Head("flow", "maturity.assessment", payload);

        Assert.Equal(("workflow", "maturity.assessment"), (own!.Kind, own.Key));
        Same("""
            { "slug": "assessment", "model": "assessment", "statuses": [ { "slug": "draft", "initial": true } ], "transitions": [ { "slug": "send", "from": [ "draft" ], "to": "draft" } ],
              "legacy": { "workflow": "maturity-assessment", "stages": { "a": "draft" } } }
            """, own.PayloadJson);
    }

    [Fact]
    public void A_screen_and_a_module_give_back_their_header_without_the_converters_own_names()
    {
        var screen = DefinitionSections.Head("screen", "shop.list", O("""
            { "screen": { "module": "shop", "slug": "list", "purpose": "list", "sort": [ "name" ], "origin": { "kind": "screen", "key": "shop.list", "props": [ "purpose", "sort" ] } }, "pages": {} }
            """));
        Assert.Equal(("screen", "shop.list"), (screen!.Kind, screen.Key));
        Same("{ \"purpose\": \"list\", \"sort\": [ \"name\" ] }", screen.PayloadJson);

        var module = DefinitionSections.Head("module", "shop", O("""
            { "module": { "slug": "shop", "enabled": true, "order": 3, "origin": { "kind": "module", "key": "shop", "props": [ "enabled", "order" ] } }, "menu": {} }
            """));
        Assert.Equal(("module", "shop"), (module!.Kind, module.Key));
        Same("{ \"enabled\": true, \"order\": 3 }", module.PayloadJson);
    }

    // ---- missing sections ----

    [Theory]
    [InlineData("model", "{ \"model\": { \"module\": \"m\", \"slug\": \"x\", \"origin\": { \"kind\": \"model\", \"key\": \"m.x\", \"props\": [ \"fields\", \"rules\" ] } } }", "model", "{}")]
    [InlineData("model", "{ \"model\": { \"module\": \"m\", \"slug\": \"x\", \"titleField\": \"a\" }, \"fields\": [] }", "model", "{ \"titleField\": \"a\", \"fields\": [] }")]
    [InlineData("flow", "{ \"flow\": { \"slug\": \"x\", \"model\": \"x\" } }", "workflow", "{ \"slug\": \"x\", \"model\": \"x\" }")]
    [InlineData("screen", "{ \"screen\": { \"module\": \"m\", \"slug\": \"x\", \"purpose\": \"list\" } }", "screen", "{ \"purpose\": \"list\" }")]
    [InlineData("module", "{ \"module\": { \"slug\": \"x\", \"enabled\": false } }", "module", "{ \"enabled\": false }")]
    public void A_missing_section_is_the_default(string kind, string payload, string oldKind, string flat)
    {
        var container = DefinitionSections.Expand(kind, "m.x", O(payload));
        Assert.Empty(container.Problems);
        var own = Assert.Single(container.Definitions);
        Assert.Equal((oldKind, "m.x"), (own.Kind, own.Key));
        Same(flat, own.PayloadJson);
    }

    [Theory]
    [InlineData("model", "{ \"pages\": {} }")]
    [InlineData("flow", "{ \"actors\": {} }")]
    [InlineData("screen", "{ \"screen\": { \"module\": \"m\", \"slug\": \"x\", \"origin\": { \"kind\": \"page\", \"key\": \"x\", \"props\": [] } }, \"pages\": { \"x\": { \"title\": { \"en\": \"C\", \"fa\": \"س\" }, \"payload\": { \"layout\": \"x\" } } } }")]
    [InlineData("module", "{ \"module\": { \"slug\": \"core\" }, \"contents\": { \"models\": [] } }")]
    public void A_container_without_a_head_of_its_own_gives_only_what_it_holds(string kind, string payload)
    {
        var container = DefinitionSections.Expand(kind, "m.x", O(payload));
        Assert.Empty(container.Problems);
        Assert.DoesNotContain(container.Definitions, d => d.Own);
    }

    [Fact]
    public void Todays_flat_payloads_are_not_sectioned_and_every_flow_is()
    {
        Assert.False(DefinitionSections.IsSectioned("model", O("{ \"titleField\": \"a\", \"fields\": [], \"rules\": [], \"legacy\": { \"recordType\": \"x\" } }")));
        Assert.False(DefinitionSections.IsSectioned("screen", O("{ \"purpose\": \"form\", \"page\": {}, \"form\": {} }")));
        Assert.False(DefinitionSections.IsSectioned("module", O("{ \"enabled\": true, \"order\": 1 }")));
        Assert.True(DefinitionSections.IsSectioned("model", O("{ \"model\": {} }")));
        Assert.True(DefinitionSections.IsSectioned("model", O("{ \"fields\": [], \"rules\": { \"validation\": [] } }")));
        Assert.True(DefinitionSections.IsSectioned("screen", O("{ \"forms\": {} }")));
        Assert.True(DefinitionSections.IsSectioned("module", O("{ \"module\": {} }")));
        Assert.True(DefinitionSections.IsSectioned("flow", O("{}")));
        Assert.False(DefinitionSections.IsContainerKind("page"));
    }

    // ---- problems ----

    [Theory]
    [InlineData("model", "{ \"model\": {}, \"tables\": {} }", "/tables")]
    [InlineData("screen", "{ \"screen\": {}, \"routes\": {} }", "/routes")]
    [InlineData("model", "{ \"pages\": { \"a\": { \"title\": \"A\", \"payload\": {} } } }", "/pages/a/title")]
    [InlineData("model", "{ \"pages\": { \"a\": 1 } }", "/pages/a")]
    [InlineData("model", "{ \"pages\": [] }", "/pages")]
    [InlineData("model", "{ \"pages\": { \"a\": { \"title\": { \"en\": \"A\", \"fa\": \"ا\" }, \"payload\": {}, \"version\": 0 } } }", "/pages/a/version")]
    [InlineData("screen", "{ \"screen\": {}, \"sources\": { \"s\": { \"title\": { \"en\": \"S\", \"fa\": \"س\" }, \"payload\": {}, \"owner\": \"x\" } } }", "/sources/s/owner")]
    [InlineData("model", "{ \"model\": { \"origin\": { \"kind\": \"model\" } } }", "/model/origin")]
    [InlineData("model", "{ \"model\": { \"origin\": { \"kind\": \"chart\", \"key\": \"c\", \"props\": [] } } }", "/model/origin")]
    [InlineData("model", "{ \"model\": { \"origin\": { \"kind\": \"model\", \"key\": \"m.x\", \"props\": [ \"colour\" ] } } }", "/model/origin/props")]
    [InlineData("flow", "{ \"flow\": [] }", "/flow")]
    public void A_wrong_section_is_a_problem_at_its_pointer_never_dropped(string kind, string payload, string pointer)
        => Assert.Contains(DefinitionSections.Expand(kind, "m.x", O(payload)).Problems, p => p.Pointer == pointer);

    [Fact]
    public void A_key_held_twice_is_reported_with_both_sources()
    {
        var duplicates = DefinitionSections.Duplicates([("model/core/a.x.json", "page", "kpi"), ("page/core/kpi.json", "page", "kpi"), ("model/core/a.x.json", "form", "kpi"), ("model/core/a.x.json", "page", "other")]);
        var duplicate = Assert.Single(duplicates);
        Assert.Equal(("page", "kpi", "model/core/a.x.json", "page/core/kpi.json"), duplicate);
    }

    // ---- the shipped package: every head kind, packed by the guideline's mapping table, comes back unchanged ----

    [Fact]
    public void Every_shipped_model_record_type_workflow_screen_and_module_comes_back_unchanged_from_its_sections()
    {
        var checkedCount = 0;
        foreach (var oldKind in new[] { "model", "record-type", "workflow", "screen", "module" })
            foreach (var d in ShippedDefinitions.All(oldKind))
            {
                var (kind, key, sectioned) = SpecSections.Pack(oldKind, d.Key, d.Payload);
                Assert.True(DefinitionSections.IsSectioned(kind, sectioned), $"{oldKind} {d.Key}: not read as sectioned");
                var container = DefinitionSections.Expand(kind, key, sectioned);
                Assert.True(container.Problems.Count == 0, $"{oldKind} {d.Key}: " + string.Join("; ", container.Problems.Select(p => p.Pointer + " " + p.Message)));
                var own = Assert.Single(container.Definitions);
                Assert.Equal((oldKind, d.Key), (own.Kind, own.Key));
                Assert.True(JsonNode.DeepEquals(d.Payload, JsonNode.Parse(own.PayloadJson)), $"{oldKind} {d.Key}: {own.PayloadJson}");
                checkedCount++;
            }
        Assert.True(checkedCount > 100, "the package was read: " + checkedCount);
    }

    // ---- SCRUM-1250 (N4): flow timers and model singleton, reminders and search have their rows ----

    [Theory]
    [InlineData("model", "m.x", "{ \"fields\": [ { \"slug\": \"a\", \"type\": \"text\" } ], \"singleton\": true, \"reminders\": [ { \"field\": \"a\", \"days\": 3 } ], \"search\": { \"fields\": [ \"a\" ] } }")]
    [InlineData("workflow", "m.x", "{ \"slug\": \"x\", \"model\": \"x\", \"statuses\": [ { \"slug\": \"open\", \"initial\": true } ], \"transitions\": [], \"timers\": [ { \"status\": \"open\", \"afterHours\": 4 } ] }")]
    public void The_new_rows_come_back_from_their_sections_and_an_edit_goes_back_in(string oldKind, string key, string flat)
    {
        var (kind, containerKey, sectioned) = SpecSections.Pack(oldKind, key, O(flat));
        Assert.Empty(DefinitionSections.Unread(kind, sectioned));   // each of them is read
        var container = DefinitionSections.Expand(kind, containerKey, sectioned);
        Assert.Empty(container.Problems);
        var own = Assert.Single(container.Definitions);
        Same(flat, own.PayloadJson);
        if (oldKind == "model")
        {
            Assert.True((bool?)sectioned["model"]!["singleton"] == true);
            Assert.NotNull(sectioned["reminders"]);
            Assert.NotNull(sectioned["search"]);
        }
        else Assert.NotNull(sectioned["timers"]);

        var edited = O(own.PayloadJson);
        if (oldKind == "model") edited["search"] = O("{ \"fields\": [ \"a\", \"b\" ] }");
        else edited["timers"] = JsonNode.Parse("[ { \"status\": \"open\", \"afterHours\": 8 } ]");
        var next = O(sectioned.ToJsonString());
        Assert.Null(DefinitionSections.Replace(kind, next, own, edited));
        Same(edited.ToJsonString(), Assert.Single(DefinitionSections.Expand(kind, containerKey, next).Definitions).PayloadJson);
    }

    // ---- SCRUM-1250 (N5): a filled section nothing reads and an unknown property of a read section are told ----

    [Theory]
    [InlineData("flow", "{ \"flow\": { \"slug\": \"x\", \"model\": \"x\" }, \"actors\": { \"clerk\": {} } }", "/actors", true)]
    [InlineData("model", "{ \"model\": { \"module\": \"m\", \"slug\": \"x\" }, \"fields\": [], \"numbering\": { \"prefix\": \"A\" } }", "/numbering", true)]
    [InlineData("model", "{ \"model\": { \"module\": \"m\", \"slug\": \"x\", \"colour\": \"red\" }, \"fields\": [] }", "/model/colour", false)]
    [InlineData("model", "{ \"model\": { \"module\": \"m\", \"slug\": \"x\" }, \"fields\": [], \"storage\": { \"indexes\": [], \"engine\": \"x\" } }", "/storage/engine", false)]
    [InlineData("module", "{ \"module\": { \"slug\": \"shop\", \"licence\": \"x\" } }", "/module/licence", false)]
    [InlineData("module", "{ \"module\": { \"slug\": \"shop\" }, \"menu\": { \"rule\": \"Always\", \"shade\": 1, \"items\": [] } }", "/menu/shade", false)]
    [InlineData("module", "{ \"module\": { \"slug\": \"shop\" }, \"menu\": { \"rule\": \"Always\", \"items\": [ { \"page\": \"a\", \"colour\": 1 } ] } }", "/menu/items/0/colour", false)]
    [InlineData("module", "{ \"module\": { \"slug\": \"shop\" }, \"contents\": { \"models\": [], \"widgets\": [] } }", "/contents/widgets", false)]
    public void A_place_nothing_reads_is_told_in_both_languages_and_the_same_stored_value_is_not(string kind, string payload, string pointer, bool section)
    {
        var place = Assert.Single(DefinitionSections.Unread(kind, O(payload)));
        Assert.Equal((pointer, section), (place.Pointer, place.Section));
        var error = Assert.Single(PEMS.Persistence.Services.DefinitionService.UnreadErrors(kind, payload));
        Assert.Equal((pointer, section ? "unread-section" : "unknown-property"), (error.Pointer, error.Code));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.False(string.IsNullOrWhiteSpace(error.MessageFa));
        Assert.NotEqual(error.Message, error.MessageFa);
        // a row already stored so is not refused again for it: the published value is the same
        Assert.Empty(DefinitionSections.Unread(kind, O(payload), O(payload)));
        Assert.Empty(PEMS.Persistence.Services.DefinitionService.UnreadErrors(kind, payload, payload));
    }

    [Fact]
    public void Every_shipped_container_has_no_place_nothing_reads()
    {
        var count = 0;
        foreach (var kind in DefinitionSections.ContainerKinds)
        {
            var dir = Path.Combine(ShippedDefinitions.Folder, kind);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
            {
                var payload = (JsonObject)JsonNode.Parse(File.ReadAllText(file))!["payload"]!;
                var places = DefinitionSections.Unread(kind, payload);
                Assert.True(places.Count == 0, file + ": " + string.Join(", ", places.Select(p => p.Pointer)));
                count++;
            }
        }
        Assert.True(count > 100, "the package was read: " + count);
    }

    [Fact]
    public void A_module_menu_section_is_served_as_the_menu_of_the_module_and_an_empty_one_is_not()
    {
        var container = DefinitionSections.Expand("module", "shop", O("""
            { "module": { "slug": "shop" }, "menu": { "rule": "Always", "order": 3, "title": { "en": "Shop", "fa": "F" }, "items": [ { "order": 1, "page": "shop-orders" } ] } }
            """));
        Assert.Empty(container.Problems);
        var menu = Assert.Single(container.Definitions, d => d.Kind == "menu");
        Assert.Equal(("shop-menu", "/menu"), (menu.Key, menu.Pointer));
        Assert.Equal(new[] { "shop", "shop-orders" }, JsonNode.Parse(menu.PayloadJson)!["items"]!.AsArray().Select(i => (string?)i!["key"]));
        Assert.DoesNotContain(DefinitionSections.Expand("module", "shop", O("""{ "module": { "slug": "shop" }, "menu": {} }""")).Definitions, d => d.Kind == "menu");
    }

    // ---- the loader (FileDefinitionStore), the seeder and the shipped-file reader ----

    private static IDefinitionKind[] Kinds()
    {
        var registry = new PemsComponentRegistry();
        return ShippedKinds.Build(registry, new ComponentManifestCatalog(registry));
    }

    private FileDefinitionStore Store() => new(Kinds(), new DefinitionLimits(), new DefinitionFileOptions { Folder = _folder, FailOnInvalid = false, Watch = false }, FilesOwnership.For(Kinds()));

    private void Write(string kind, string key, JsonObject envelope)
    {
        var path = Path.Combine(_folder, kind, "core", key + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, envelope.ToJsonString());
    }

    private static JsonObject Envelope(string kind, string key, JsonNode payload) => new()
    {
        ["kind"] = kind, ["key"] = key, ["appKey"] = "core", ["version"] = 2,
        ["title"] = new JsonObject { ["en"] = "Admin change sets", ["fa"] = "مجموعه‌های تغییر" },
        ["description"] = new JsonObject { ["en"] = "The container", ["fa"] = "ظرف" },
        ["payload"] = payload,
    };

    /// <summary>The admin change-set model sectioned, holding the shipped page kpi and the first shipped data source (each valid by its kind).</summary>
    private static (JsonObject Container, string SourceKey) AdminContainer()
    {
        var (_, _, container) = SpecSections.Pack("model", "admin.change-set", ShippedDefinitions.Payload("model", "admin.change-set"));
        var page = ShippedDefinitions.Load("page", "kpi");
        var source = ShippedDefinitions.All("data-source")[0];
        container["pages"] = new JsonObject { ["kpi"] = new JsonObject { ["version"] = 1, ["title"] = page["title"]!.DeepClone(), ["payload"] = page["payload"]!.DeepClone() } };
        container["sources"] = new JsonObject
        {
            [source.Key] = new JsonObject
            {
                ["version"] = 4, ["title"] = source.Envelope["title"]!.DeepClone(), ["description"] = new JsonObject { ["en"] = "Held", ["fa"] = "نگه‌داشته" }, ["payload"] = source.Payload.DeepClone(),
            },
        };
        return (container, source.Key);
    }

    [Fact]
    public async Task The_loader_serves_each_held_definition_by_its_old_address_and_the_head_by_its_key()
    {
        var (container, sourceKey) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        using var store = Store();

        Assert.True(store.Problems.Count == 0, string.Join("; ", store.Problems.Select(p => p.File + p.Pointer + " " + p.Message)));
        var page = await store.GetPublishedAsync("page", "kpi");
        Same(ShippedDefinitions.Load("page", "kpi")["payload"]!.ToJsonString(), page!.PayloadJson);
        Same(ShippedDefinitions.Load("page", "kpi")["title"]!.ToJsonString(), page.TitleJson!);
        Assert.Equal(1, page.VersionNumber);
        var model = await store.GetPublishedAsync("model", "admin.change-set");
        Same(ShippedDefinitions.Payload("model", "admin.change-set").ToJsonString(), model!.PayloadJson);
        Same("{\"en\":\"Admin change sets\",\"fa\":\"مجموعه‌های تغییر\"}", model.TitleJson!);
        Assert.Equal(2, model.VersionNumber);   // the head takes the container's envelope
        var source = Assert.Single(await store.ListPublishedAsync("data-source"), d => d.Key == sourceKey);
        Assert.Equal(4, source.VersionNumber);
        Same("{\"en\":\"Held\",\"fa\":\"نگه‌داشته\"}", store.DescriptionOf("data-source", sourceKey)!);
        Same("{\"en\":\"The container\",\"fa\":\"ظرف\"}", store.DescriptionOf("model", "admin.change-set")!);
    }

    [Fact]
    public async Task A_record_type_container_is_served_as_the_record_type_not_as_a_model()
    {
        // the package ships no record type any more; one an administrator made is served as before
        var type = O("""{"titleField":"name","fields":[{"name":"name","type":"text","maxLength":100,"title":{"en":"Name","fa":"نام"}}]}""");
        var (kind, key, container) = SpecSections.Pack("record-type", "desk-ticket", type);
        Write(kind, key, Envelope(kind, key, container));
        using var store = Store();

        Assert.True(store.Problems.Count == 0, string.Join("; ", store.Problems.Select(p => p.File + p.Pointer + " " + p.Message)));
        Same(type.ToJsonString(), (await store.GetPublishedAsync("record-type", "desk-ticket"))!.PayloadJson);
        Assert.Null(await store.GetPublishedAsync("model", key));
    }

    [Fact]
    public void A_key_in_a_container_and_in_its_own_file_is_a_start_problem()
    {
        var (container, _) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        Write("page", "kpi", ShippedDefinitions.Load("page", "kpi"));
        using var store = Store();
        Assert.Contains(store.Problems, p => p.File == "page/core/kpi.json" && p.Message.Contains("model/core/admin.change-set.json", StringComparison.Ordinal));
        Assert.Throws<InvalidOperationException>(() => new FileDefinitionStore(Kinds(), new DefinitionLimits(), new DefinitionFileOptions { Folder = _folder, Watch = false }, FilesOwnership.For(Kinds())));
    }

    [Fact]
    public void A_held_payload_its_old_kind_refuses_is_a_problem_at_its_place_in_the_container()
    {
        var (container, _) = AdminContainer();
        container["pages"]!["kpi"]!["payload"] = new JsonObject { ["regions"] = "not-an-object" };
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        using var store = Store();
        Assert.Contains(store.Problems, p => p.Pointer.StartsWith("/payload/pages/kpi/payload", StringComparison.Ordinal));
        Assert.Empty(store.All);   // an invalid container gives nothing, as an invalid file does
    }

    [Fact]
    public void The_seeder_ships_each_held_definition_with_its_description_under_its_old_kind()
    {
        var (container, sourceKey) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        var package = SystemDefinitionSeeder.LoadPackage(Kinds(), new DefinitionLimits(), _folder);
        Assert.Equal(new[] { "data-source", "model", "page" }, package.Select(d => d.Kind).Order(StringComparer.Ordinal).ToArray());
        var source = Assert.Single(package, d => d.Kind == "data-source");
        Assert.Equal(sourceKey, source.Key);
        Same("{\"en\":\"Held\",\"fa\":\"نگه‌داشته\"}", source.DescriptionJson!);
    }

    [Fact]
    public void The_shipped_file_reader_finds_a_held_definition_and_a_flat_file_alike()
    {
        var (container, _) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        var form = ShippedDefinitions.All("form")[0];
        Write("form", form.Key, form.Envelope);

        var page = ShippedDefinitionFiles.Find(_folder, "page", "kpi");
        Assert.True(page!.Held);
        Assert.Equal("page", (string?)page.Envelope["kind"]);
        Same(ShippedDefinitions.Load("page", "kpi")["payload"]!.ToJsonString(), page.PayloadJson);
        Assert.False(ShippedDefinitionFiles.Find(_folder, "form", form.Key)!.Held);
        Assert.Contains(ShippedDefinitionFiles.OfKind(_folder, "model"), d => d.Key == "admin.change-set" && d.Held);
        Assert.Null(ShippedDefinitionFiles.Find(_folder, "page", "missing"));
    }

    [Fact]
    public void The_admin_bootstrap_reads_a_sectioned_admin_model()
    {
        var (container, _) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        var model = Assert.Single(AdminModule.ShippedModels(_folder));
        Assert.Equal("admin.change-set", model.Key);
        Same(ShippedDefinitions.Payload("model", "admin.change-set").ToJsonString(), model.PayloadJson);
    }

    // ---- an old key keeps answering after its conversion ----

    private sealed class MemoryStore(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(d => d.Kind == kind).ToList());
    }

    private static PublishedDefinition Def(string kind, string key, string payload) => new(kind, key, "core", 1, payload, "h");

    [Fact]
    public async Task A_record_type_converted_to_a_model_answers_by_its_old_key_and_a_published_record_type_still_wins()
    {
        var model = Def("model", "survey.answer", "{\"fields\":[{\"slug\":\"comment\",\"type\":\"text\"}],\"legacy\":{\"recordType\":\"survey-answer\"}}");
        var other = Def("model", "survey.question", "{\"fields\":[{\"slug\":\"text\",\"type\":\"text\"}],\"legacy\":{\"recordType\":\"survey-question\"}}");

        var converted = await new RecordTypeRegistry(new MemoryStore(other, model)).GetAsync("survey-answer", CancellationToken.None);
        Assert.Equal(("survey.answer", true), (converted!.Key, converted.IsModel));

        var kept = await new RecordTypeRegistry(new MemoryStore(model, Def("record-type", "survey-answer", "{\"fields\":[{\"name\":\"Comment\",\"type\":\"text\"}]}"))).GetAsync("survey-answer", CancellationToken.None);
        Assert.Equal(("survey-answer", false), (kept!.Key, kept.IsModel));

        Assert.Null(await new RecordTypeRegistry(new MemoryStore(model)).GetAsync("survey-response", CancellationToken.None));
    }

    [Fact]
    public void A_page_without_a_title_has_the_texts_of_its_container_and_keeps_none_of_them_when_it_is_edited()   // SCRUM-1443
    {
        const string title = """{"en":"Orders","fa":"سفارش‌ها"}""", about = """{"en":"All orders","fa":"همه سفارش‌ها"}""";
        var screen = O("""
            { "pages": { "short": { "layout": "x", "rows": { "provider": "record" } }, "own": { "title": { "en": "Mine", "fa": "من" }, "layout": "x" }, "whole": { "payload": { "layout": "x" } } } }
            """);
        void Served()
        {
            var index = DefinitionSectionIndex.Build([new StoredContainer("screen", "m.s", "core", 1, screen.ToJsonString(), title, about)]);
            foreach (var page in new[] { "short", "whole" })
            {
                Same(title, index.Find("page", page)!.Definition.TitleJson!);
                Same(about, index.Find("page", page)!.DescriptionJson!);
            }
            Same(title, index.Find("data-source", "short-grid")!.Definition.TitleJson!);
            Same(title, index.Find("data-source", "short-grid")!.DescriptionJson!);   // described by its title, as before
            Same("""{"en":"Mine","fa":"من"}""", index.Find("page", "own")!.DescriptionJson!);
        }
        Served();
        Assert.Null(DefinitionSections.Edit("screen", "m.s", screen, "page", "short", page => { page["permission"] = "Shop.View"; return null; }));
        Assert.NotNull(screen["pages"]!["short"]!["payload"]);   // written out in its place
        Assert.Null(screen["pages"]!["short"]!["title"]);
        Served();
    }

    // ---- SCRUM-1315: the four kinds stored ----

    [Fact]
    public void SCRUM_1315_the_index_serves_old_keys_from_stored_containers_and_never_a_container_as_itself()
    {
        var screen = new JsonObject { ["forms"] = new JsonObject { ["f1"] = Entry("""{"id":"f1"}""") } };
        var index = DefinitionSectionIndex.Build([
            new StoredContainer("screen", "m.s", "core", 3, screen.ToJsonString(), """{"en":"S","fa":"ص"}"""),
            new StoredContainer("model", "m.flat", "core", 1, """{"fields":[]}""", null),   // today's flat shape: an old row, not a container
        ]);
        var held = index.Find("form", "f1");
        Assert.NotNull(held);
        Same("""{"id":"f1"}""", held!.Definition.PayloadJson);
        Assert.Equal(("screen", "m.s", false), (held.ContainerKind, held.ContainerKey, held.SameRow));
        Assert.True(index.IsContainer("screen", "m.s"));
        Assert.False(index.IsContainer("model", "m.flat"));
        Assert.Null(index.Find("model", "m.flat"));
        Assert.Null(DefinitionSections.FlatOf("screen", "m.s", screen.ToJsonString()));
        Same("""{"fields":[]}""", DefinitionSections.FlatOf("model", "m.flat", """{"fields":[]}""")!);
    }

    [Fact]
    public void SCRUM_1328_a_stored_screen_whose_page_moved_into_a_model_serves_nothing_not_even_its_menu_link()
    {
        static JsonObject Page(string menu) => O("""{ "pages": { "lines": { "version": 1, "title": { "en": "L", "fa": "ر" }, "payload": { "layout": "x" } } }, "menu": """ + menu + " }");
        var model = Page("""{ "in": "m", "order": 2, "page": "lines" }""");
        model["model"] = O("""{ "module": "m", "slug": "line" }""");
        var old = new StoredContainer("screen", "m.lines", "core", 1, Page("""{ "in": "m", "order": 2 }""").ToJsonString(), null);

        var index = DefinitionSectionIndex.Build([old, new StoredContainer("model", "m.line", "core", 1, model.ToJsonString(), null)]);
        Assert.All(index.All, h => Assert.Equal("model", h.ContainerKind));   // so ArchiveUnshippedAsync takes the old screen out of publication
        Assert.Equal("m.line-model-menu", Assert.Single(index.List("menu")).Key);
        Assert.Equal("m.lines-screen-menu", Assert.Single(DefinitionSectionIndex.Build([old]).List("menu")).Key);
    }

    [Fact]
    public void SCRUM_1315_an_old_document_put_back_into_its_container_reads_back_as_edited_and_keeps_what_the_converter_added()
    {
        var (kind, key, payload) = SpecSections.Pack("record-type", "hr-employee", O("""{"titleField":"name","fields":[{"name":"name"}],"permissions":{"read":"R"},"rules":[]}"""));
        payload["forms"] = new JsonObject { ["hr-employee.new"] = Entry("""{"id":"a"}""") };
        var head = DefinitionSections.Head(kind, key, payload)!;
        var edited = O(head.PayloadJson);
        edited["titleField"] = "code";
        edited.Remove("rules");
        edited["search"] = O("""{"fields":["code"]}""");
        Assert.Null(DefinitionSections.Replace(kind, payload, head, edited));
        Same(edited.ToJsonString(), DefinitionSections.Head(kind, key, payload)!.PayloadJson);
        Assert.Equal("hr-employee", payload["model"]!["legacy"]!["recordType"]!.GetValue<string>());

        // a member: its payload is replaced, its title stays; the designers' edit goes the same way
        Assert.Null(DefinitionSections.Edit(kind, key, payload, "form", "hr-employee.new", form => { form["id"] = "b"; return null; }));
        Same("""{"id":"b"}""", payload["forms"]!["hr-employee.new"]!["payload"]!.ToJsonString());
        Assert.Equal("Old", payload["forms"]!["hr-employee.new"]!["title"]!["en"]!.GetValue<string>());
        // a property no section takes is refused, not dropped
        edited["nonsense"] = 1;
        Assert.NotNull(DefinitionSections.Replace(kind, payload, DefinitionSections.Head(kind, key, payload)!, edited));
    }

    // ---- SCRUM-1316: customization per member ----

    private static JsonObject Pages(params (string Key, string Payload)[] pages)
    {
        var entries = new JsonObject();
        foreach (var (key, payload) in pages) entries[key] = Entry(payload);
        return new JsonObject { ["pages"] = entries };
    }

    [Fact]
    public void SCRUM_1316_an_upgrade_keeps_only_the_members_the_customer_changed_and_takes_the_product_for_the_rest()
    {
        var before = Pages(("a", """{"v":1}"""), ("b", """{"v":1}"""));
        var published = Pages(("a", """{"v":"mine"}"""), ("b", """{"v":1}"""));
        var now = Pages(("a", """{"v":2}"""), ("b", """{"v":2}"""), ("c", """{"v":2}"""));

        var up = DefinitionMembers.Upgrade("screen", "m.s", before, published, now)!;
        var pages = O(up.PayloadJson)["pages"]!;
        Same("""{"v":"mine"}""", pages["a"]!["payload"]!.ToJsonString());   // the customer's
        Same("""{"v":2}""", pages["b"]!["payload"]!.ToJsonString());        // not changed by the customer: upgraded
        Same("""{"v":2}""", pages["c"]!["payload"]!.ToJsonString());        // new in the product: added
        Assert.Equal(new[] { "page a" }, up.Kept);
    }

    [Fact]
    public void SCRUM_1316_a_customized_head_and_a_removed_member_stay_and_a_change_the_product_now_ships_is_not_kept()
    {
        var (kind, key, before) = SpecSections.Pack("model", "m.x", O("""{"titleField":"badge","fields":[{"name":"badge"}]}"""));
        foreach (var (name, value) in Pages(("p", """{"v":1}"""), ("q", """{"v":1}"""), ("r", """{"v":1}"""))) before[name] = value!.DeepClone();
        var published = (JsonObject)before.DeepClone();
        Assert.Null(DefinitionSections.Edit(kind, key, published, "model", key, head => { head["titleField"] = "code"; return null; }));
        ((JsonObject)published["pages"]!).Remove("q");
        published["pages"]!["r"]!["payload"] = O("""{"v":2}""");
        var now = (JsonObject)before.DeepClone();
        now["fields"] = JsonNode.Parse("""[{"name":"badge"},{"name":"extra"}]""");
        foreach (var page in new[] { "p", "q", "r" }) now["pages"]![page]!["payload"] = O("""{"v":2}""");

        var up = DefinitionMembers.Upgrade(kind, key, before, published, now)!;
        var result = O(up.PayloadJson);
        Same("""{"titleField":"code","fields":[{"name":"badge"},{"name":"extra"}]}""", DefinitionSections.Head(kind, key, result)!.PayloadJson);   // the customer's head, with what the product adds
        Same("""{"v":2}""", result["pages"]!["p"]!["payload"]!.ToJsonString());
        Assert.Null(result["pages"]!["q"]);                                                               // removed by the customer: stays removed
        Same("""{"v":2}""", result["pages"]!["r"]!["payload"]!.ToJsonString());
        Assert.Equal(new[] { "model m.x", "page q" }, up.Kept.OrderBy(k => k, StringComparer.Ordinal));
    }

    /// <summary>SCRUM-1415: a new part of a model reaches a customer who changed another part of it; the customer's changes, removals and values stay.</summary>
    [Fact]
    public void SCRUM_1415_a_customized_head_gets_what_the_product_adds_to_it()
    {
        static JsonObject Model(string title, string storage, string fields, string access = """{ "view": "Desk.View" }""")
            => O($$"""{ "model": { "module": "desk", "slug": "ticket", "title": {{title}} }, "storage": {{storage}}, "access": {{access}}, "fields": [ {{fields}} ] }""");
        const string Code = """{ "slug": "code", "type": "text" }""", Note = """{ "slug": "note", "type": "text" }""", Mine = """{ "slug": "mine", "type": "text" }""", From = """{ "slug": "valid-from", "type": "date" }""";
        const string Shipped = """{ "adopt": { "table": { "name": "Tickets" }, "columns": { "code": "Code", "note": "Note" } } }""";
        var before = Model("\"Ticket\"", Shipped, Code + "," + Note);
        var published = Model("\"Request\"", """{ "adopt": { "table": { "name": "Tickets" }, "columns": { "code": "Code", "note": "Note", "mine": "Mine" } } }""", """{ "slug": "code", "type": "text", "maxLength": 5 },""" + Mine, """{ "view": "Desk.Mine" }""");
        var now = Model("\"Ticket\"", """{ "adopt": { "table": { "name": "Tickets" }, "columns": { "code": "Code", "note": "Note", "valid-from": "ValidFrom" } }, "attachments": { "link": "TicketId" } }""",
            """{ "slug": "code", "type": "text", "required": true },""" + Note + "," + From, """{ "view": "Desk.View", "delete": "Desk.Delete" }""");

        var up = DefinitionMembers.Upgrade("model", "desk.ticket", before, published, now)!;
        Assert.Equal(["model desk.ticket"], up.Kept);
        // added: the attachments, the column and the field; kept: the title, the own column and field, the changed field, the removed note, and the access the customer set
        Same(Model("\"Request\"", """{ "adopt": { "table": { "name": "Tickets" }, "columns": { "code": "Code", "note": "Note", "mine": "Mine", "valid-from": "ValidFrom" } }, "attachments": { "link": "TicketId" } }""",
            """{ "slug": "code", "type": "text", "maxLength": 5 },""" + Mine + "," + From, """{ "view": "Desk.Mine" }""").ToJsonString(), up.PayloadJson);
        // without them it is the head as the customer has it
        Same(published.ToJsonString(), DefinitionMembers.Upgrade("model", "desk.ticket", before, published, now, additions: false)!.PayloadJson);
    }

    [Theory]
    [InlineData("""{ "a": 1 }""", """{ "a": 1 }""", """{ "b": 2 }""", """{ "a": 1 }""")]                                              // renamed by the product: nothing is added beside it
    [InlineData("""{ "a": 1 }""", """{ "a": 5 }""", """{ "a": 1, "b": 2 }""", """{ "a": 5 }""")]                                      // a plain value changed: the object is the customer's
    [InlineData("""{ "a": 1 }""", """{ "a": 1, "b": 9 }""", """{ "a": 1, "b": 2 }""", """{ "a": 1, "b": 9 }""")]                      // the customer has one of that name
    [InlineData("""{ "o": { "x": 1 } }""", """{ }""", """{ "o": { "x": 1, "y": 2 } }""", """{ }""")]                                  // removed by the customer
    [InlineData("""{ "o": { "x": 1 }, "p": 1 }""", """{ "o": { "x": 1 }, "p": 2 }""", """{ "o": { "x": 1, "y": 2 }, "p": 1 }""", """{ "o": { "x": 1, "y": 2 }, "p": 2 }""")]
    [InlineData("""{ "l": ["a"] }""", """{ "l": ["b"] }""", """{ "l": ["a", "c"] }""", """{ "l": ["b"] }""")]                         // a list of plain values is one value
    [InlineData("""{ "access": { "everyone": ["read"] } }""", """{ "access": { "everyone": ["read"] } }""", """{ "access": { "everyone": ["read"], "gates": {} } }""", """{ "access": { "everyone": ["read"], "gates": {} } }""")]
    [InlineData("""{ "access": { "everyone": ["read"] } }""", """{ "access": { "everyone": [] } }""", """{ "access": { "everyone": ["read"], "grants": [1] } }""", """{ "access": { "everyone": [] } }""")]   // an access the customer changed stays whole
    public void SCRUM_1415_only_additions_beside_untouched_values_are_taken(string before, string mine, string now, string expected)
    {
        var target = O(mine);
        DefinitionAdditions.Take(target, O(before), O(now));
        Same(expected, target.ToJsonString());
    }

    [Fact]
    public void SCRUM_766_a_module_that_is_switched_off_stays_off_and_gets_the_products_settings()
    {
        static JsonObject Module(string enabled, string settings) => O($$$"""{"module":{"slug":"m","enabled":{{{enabled}}},"origin":{"kind":"module","key":"m","props":["enabled","settings"]}},"settings":{{{settings}}}}""");
        var up = DefinitionMembers.Upgrade("module", "m", Module("true", """{"old":1}"""), Module("false", """{"old":1}"""), Module("true", """{"new":2}"""))!;
        Same("""{"enabled":false,"settings":{"new":2}}""", DefinitionSections.Head("module", "m", O(up.PayloadJson))!.PayloadJson);
        Assert.Equal(["module m"], up.Kept);
    }

    [Fact]
    public void SCRUM_1316_a_flat_same_key_row_goes_into_the_head_of_its_container_and_an_unchanged_one_takes_the_container()
    {
        var flatShipped = O("""{"titleField":"badge","fields":[{"name":"badge"}]}""");
        var (kind, key, now) = SpecSections.Pack("model", "m.x", O("""{"titleField":"badge","fields":[{"name":"badge"},{"name":"extra"}]}"""));
        foreach (var (name, value) in Pages(("p", """{"v":2}"""))) now[name] = value!.DeepClone();

        var customized = DefinitionMembers.Upgrade(kind, key, flatShipped, O("""{"titleField":"code","fields":[{"name":"badge"}]}"""), now)!;
        var result = O(customized.PayloadJson);
        Same("""{"titleField":"code","fields":[{"name":"badge"}]}""", DefinitionSections.Head(kind, key, result)!.PayloadJson);
        Same("""{"v":2}""", result["pages"]!["p"]!["payload"]!.ToJsonString());   // the members come from the container
        Assert.Equal(new[] { "model m.x" }, customized.Kept);

        var unchanged = DefinitionMembers.Upgrade(kind, key, flatShipped, (JsonObject)flatShipped.DeepClone(), now)!;
        Same(now.ToJsonString(), unchanged.PayloadJson);
        Assert.Empty(unchanged.Kept);
    }

    [Fact]
    public void SCRUM_1316_no_shipped_container_is_over_70_percent_of_the_store_limit()
    {
        // the store refuses a container file over DefinitionLimits.MaxPayloadBytes; 70% leaves room for later members (tools/unify/convert.py --check says the same)
        var limit = new DefinitionLimits().MaxPayloadBytes * 7L / 10;
        var files = DefinitionSections.ContainerKinds.Select(k => Path.Combine(ShippedDefinitions.Folder, k)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.json", SearchOption.AllDirectories)).ToList();
        Assert.NotEmpty(files);
        var over = files.Where(f => new FileInfo(f).Length > limit).Select(f => $"{Path.GetFileName(f)}: {new FileInfo(f).Length} bytes").ToList();
        Assert.True(over.Count == 0, $"over {limit} bytes, move members to another container: {string.Join(", ", over)}");
    }
}

/// <summary>
/// The converter's packing as chapter 14 states it (its mapping table, <c>origin</c>, what it adds), written here from the guideline and not from the loader, so the round trip over the
/// shipped package proves the two agree.
/// </summary>
internal static class SpecSections
{
    private static readonly Dictionary<string, Dictionary<string, (string Section, string? Property)>> Table = new()
    {
        ["record-type"] = new()
        {
            ["titleField"] = ("model", "titleField"), ["fields"] = ("fields", null), ["permissions"] = ("access", "permissions"), ["listPage"] = ("list", "page"),
            ["unique"] = ("rules", "unique"), ["rules"] = ("rules", "validation"), ["rowAccess"] = ("access", "rowAccess"), ["defaults"] = ("defaults", null),
            ["reminders"] = ("reminders", null), ["search"] = ("search", null),
        },
        ["model"] = new()
        {
            ["titleField"] = ("model", "titleField"), ["legacy"] = ("model", "legacy"), ["workflow"] = ("model", "workflow"), ["system"] = ("model", "system"), ["fields"] = ("fields", null),
            ["indexes"] = ("storage", "indexes"), ["unique"] = ("rules", "unique"), ["rules"] = ("rules", "validation"), ["rowAccess"] = ("access", "rowAccess"), ["rights"] = ("access", "rights"),
            ["adopt"] = ("storage", "adopt"),   // guideline 14 row added by SCRUM-1323 (storage.adopt)
            ["singleton"] = ("model", "singleton"), ["reminders"] = ("reminders", null), ["search"] = ("search", null),   // rows added by SCRUM-1250 (N4)
            ["index"] = ("index", null),   // row added by SCRUM-1250 (wave 2f): the knowledge-base entry of a record
            ["attachments"] = ("storage", "attachments"),   // guideline 14 row added by SCRUM-1250 E7 (storage.attachments)
            ["follows"] = ("storage", "follows"),   // guideline 14 row added by SCRUM-1130 (storage.follows)
            ["persons"] = ("storage", "persons"),   // guideline 14 row added by SCRUM-1415 (storage.persons)
            ["everyone"] = ("access", "everyone"), ["derivedOff"] = ("access", "derivedOff"), ["derived"] = ("access", "derived"), ["gates"] = ("access", "gates"), ["conditions"] = ("access", "conditions"), ["phaseAccess"] = ("access", "phaseAccess"), ["detailPage"] = ("detail", "page"), ["link"] = ("link", null), ["palette"] = ("palette", null),   // rows added by SCRUM-1250 (wave 3, E6)
            ["grants"] = ("access", "grants"), ["fixed"] = ("access", "fixed"),   // rows added by SCRUM-1398
            ["permissions"] = ("access", "permissions"), ["listPage"] = ("list", "page"),   // rows added by SCRUM-1420
        },
        ["workflow"] = new()
        {
            ["module"] = ("flow", "module"), ["context"] = ("flow", "context"), ["name"] = ("flow", "name"), ["description"] = ("flow", "description"), ["slug"] = ("flow", "slug"),
            ["model"] = ("flow", "model"), ["of"] = ("flow", "of"), ["stages"] = ("statuses", null), ["statuses"] = ("statuses", null), ["transitions"] = ("transitions", null), ["legacy"] = ("legacy", null),
            ["timers"] = ("timers", null),   // row added by SCRUM-1250 (N4)
            ["start"] = ("flow", "start"),   // guideline 14 row added by SCRUM-1080 (flow.start)
            ["rows"] = ("rows", null),   // row added by SCRUM-1250 (wave 2, Tasks): the P17 rows part of a flow
            ["facts"] = ("facts", null),   // row added by SCRUM-1069: what a flow reads besides the record's own fields
            ["contract"] = ("flow", "contract"),   // row added by SCRUM-766: what the module's definitions rely on in the workflow
        },
        ["module"] = new() { ["enabled"] = ("module", "enabled"), ["enabledFrom"] = ("module", "enabledFrom"), ["order"] = ("module", "order"), ["license"] = ("module", "license"), ["settings"] = ("settings", null) },   // SCRUM-1250 (wave 2f, Help)
    };

    /// <summary>(container kind, container key, sectioned payload) of an old head document.</summary>
    public static (string Kind, string Key, JsonObject Payload) Pack(string oldKind, string oldKey, JsonObject flat)
    {
        var kind = oldKind switch { "record-type" => "model", "workflow" => "flow", _ => oldKind };
        var key = oldKind switch { "record-type" => "m." + oldKey, "workflow" when !oldKey.Contains('.') => "m." + oldKey, _ => oldKey };
        var head = new JsonObject();
        if (kind is "model" or "screen") { head["module"] = key.Split('.')[0]; head["slug"] = key[(key.IndexOf('.') + 1)..]; }
        if (kind == "module") head["slug"] = oldKey;
        var sections = new JsonObject { [kind] = head };
        foreach (var (prop, value) in flat)
        {
            var (section, property) = oldKind == "screen" ? ("screen", prop) : Table[oldKind][prop];
            if (property is null) sections[section] = value?.DeepClone();
            else
            {
                if (sections[section] is not JsonObject target) sections[section] = target = new JsonObject();
                target[property] = value?.DeepClone();
            }
        }
        if (oldKind == "record-type") head["legacy"] = new JsonObject { ["recordType"] = oldKey };
        if (oldKind == "workflow" && sections["legacy"] is null)
            sections["legacy"] = new JsonObject { ["workflow"] = oldKey, ["stages"] = new JsonObject() };
        head["origin"] = new JsonObject { ["kind"] = oldKind, ["key"] = oldKey, ["props"] = new JsonArray(flat.Select(p => (JsonNode?)JsonValue.Create(p.Key)).ToArray()) };
        return (kind, key, sections);
    }
}
