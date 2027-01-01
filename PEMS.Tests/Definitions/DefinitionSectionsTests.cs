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
/// SCRUM-1313 (four kinds, sectioned; docs/guidelines/14-four-kinds-structure.md): a definition (model, flow, screen, module) gives every part its member sections hold under the part's kind and
/// key with its payload unchanged, and its head (made of its sections by the mapping table); missing sections are defaults; a key held twice is a start problem; the loader, the seeder and the
/// shipped-file reader serve them by kind and key.
/// </summary>
public sealed class DefinitionSectionsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sections-" + Guid.NewGuid());

    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();

    private static void Same(string expected, string actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), $"expected {expected}\nactual   {actual}");

    private static JsonObject Entry(string payload, string en = "Old", string fa = "قدیمی")
        => new() { ["version"] = 1, ["title"] = new JsonObject { ["en"] = en, ["fa"] = fa }, ["payload"] = JsonNode.Parse(payload) };

    /// <summary>The sections of a definition that says only <paramref name="document"/>, its head.</summary>
    private static JsonObject Made(string head, string key, JsonObject document)
    {
        var payload = new JsonObject();
        Assert.Null(DefinitionSections.Edit(head, key, payload, head, key, own =>
        {
            foreach (var (name, value) in document) own[name] = value?.DeepClone();
            return null;
        }));
        return payload;
    }

    // ---- DefinitionSections: each mapping ----

    [Fact]
    public void Every_member_section_gives_its_parts_under_their_keys_with_the_payload_unchanged()
    {
        var payload = new JsonObject();
        var expected = new Dictionary<string, (string Kind, string Payload)>
        {
            ["pages"] = ("page", "{\"layout\":\"list-page\"}"), ["forms"] = ("form", "{\"id\":\"f\",\"fields\":[]}"),
            ["sources"] = ("data-source", "{\"kind\":\"provider\",\"provider\":\"x\"}"), ["actions"] = ("action", "{\"kind\":\"handler\",\"handler\":\"y\"}"),
            ["permissions"] = ("permission-set", "{\"module\":\"M\",\"permissions\":[]}"),
            ["seed"] = ("reference-data", "{\"lists\":[]}"),
            ["components"] = ("component", "{\"parameters\":{},\"instances\":[]}"), ["layouts"] = ("layout", "{\"root\":{\"tag\":\"div\"}}"),
        };
        foreach (var (section, (_, json)) in expected)
            payload[section] = new JsonObject { ["old-" + section] = Entry(json) };

        var container = DefinitionSections.Expand("module", "m", payload);

        Assert.Empty(container.Problems);
        Assert.Equal(8, container.Definitions.Count);   // no module section: the container gives no module of its own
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
        var entry = Entry("{\"lists\":[]}");
        entry["description"] = new JsonObject { ["en"] = "Why", ["fa"] = "چرا" };
        entry["version"] = 3;
        entry["appKey"] = "other";
        var held = Assert.Single(DefinitionSections.Expand("module", "core", new JsonObject { ["seed"] = new JsonObject { ["r"] = entry } }).Definitions);
        Same("{\"en\":\"Why\",\"fa\":\"چرا\"}", held.DescriptionJson!);
        Assert.Equal((3, "other"), (held.Version, held.AppKey));
    }

    [Fact]
    public void A_model_head_is_read_from_its_sections()
    {
        var payload = O("""
            { "model": { "module": "shop", "slug": "order", "titleField": "badge" },
              "storage": { "indexes": [ { "fields": [ "badge" ] } ] },
              "fields": [ { "slug": "badge", "type": "text" } ],
              "rules": { "validation": [ { "when": "x" } ], "unique": [ [ "badge" ] ] },
              "access": { "rights": { "create": [ "Shop.Clerk" ] }, "rowAccess": [ { "roles": [ "Shop.Clerk" ] } ], "permissions": { "read": [ "Shop.View" ] } },
              "list": { "page": "/p/orders" }, "pages": {} }
            """);

        var own = DefinitionSections.Head("model", "shop.order", payload);

        Assert.Equal(("model", "shop.order", true), (own!.Kind, own.Key, own.Own));
        Same("""
            { "titleField": "badge", "indexes": [ { "fields": [ "badge" ] } ], "fields": [ { "slug": "badge", "type": "text" } ],
              "rules": [ { "when": "x" } ], "unique": [ [ "badge" ] ], "rights": { "create": [ "Shop.Clerk" ] }, "rowAccess": [ { "roles": [ "Shop.Clerk" ] } ],
              "permissions": { "read": [ "Shop.View" ] }, "listPage": "/p/orders" }
            """, own.PayloadJson);
    }

    [Fact]
    public void A_flow_of_its_own_on_a_model_names_the_model()
        => Same("""{ "slug": "approval", "of": "shop.order", "statuses": [ { "slug": "sketch", "initial": true } ] }""", DefinitionSections.Head("flow", "shop.approval",
            O("""{ "flow": { "slug": "approval", "of": "shop.order" }, "statuses": [ { "slug": "sketch", "initial": true } ] }"""))!.PayloadJson);

    [Fact]
    public void A_model_flow_answers_under_its_key_with_its_statuses_and_legacy()
    {
        var payload = O("""
            { "flow": { "slug": "assessment", "model": "assessment" },
              "statuses": [ { "slug": "sketch", "initial": true } ], "transitions": [ { "slug": "send", "from": [ "sketch" ], "to": "sketch" } ],
              "legacy": { "workflow": "maturity-assessment", "stages": { "a": "sketch" } } }
            """);

        var own = DefinitionSections.Head("flow", "maturity.assessment", payload);

        Assert.Equal(("flow", "maturity.assessment"), (own!.Kind, own.Key));
        Same("""
            { "slug": "assessment", "model": "assessment", "statuses": [ { "slug": "sketch", "initial": true } ], "transitions": [ { "slug": "send", "from": [ "sketch" ], "to": "sketch" } ],
              "legacy": { "workflow": "maturity-assessment", "stages": { "a": "sketch" }, "recordType": "maturity-assessment" } }
            """, own.PayloadJson);
    }

    [Fact]
    public void A_screen_and_a_module_give_back_their_header_without_their_own_names()
    {
        var screen = DefinitionSections.Head("screen", "shop.list", O("""
            { "screen": { "module": "shop", "slug": "list", "purpose": "list", "sort": [ "name" ] }, "pages": {} }
            """));
        Assert.Equal(("screen", "shop.list"), (screen!.Kind, screen.Key));
        Same("{ \"purpose\": \"list\", \"sort\": [ \"name\" ] }", screen.PayloadJson);

        var module = DefinitionSections.Head("module", "shop", O("""
            { "module": { "slug": "shop", "enabled": true, "order": 3 }, "menu": {} }
            """));
        Assert.Equal(("module", "shop"), (module!.Kind, module.Key));
        Same("{ \"enabled\": true, \"order\": 3 }", module.PayloadJson);
    }

    [Fact]
    public void The_file_of_a_list_has_the_columns_the_list_shows()
    {
        var model = DefinitionSections.Expand("model", "shop.order", O("""
            { "model": { "module": "shop", "slug": "order" },
              "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "amount", "type": "decimal", "title": { "en": "Amount", "fa": "مبلغ" } } ],
              "list": { "orders": { "title": { "en": "Orders", "fa": "سفارش‌ها" }, "rows": { "key": "order-rows" },
                "columns": [ "code", { "key": "amount", "width": 90, "header": { "en": "Sum", "fa": "جمع" } }, { "key": "_actions", "type": "actions" } ],
                "actions": { "orders-file": { "handler": "file.export", "format": "xlsx" } } } } }
            """));
        Assert.Empty(model.Problems);
        var said = O(model.Definitions.Single(d => d.Key == "orders-file").PayloadJson)["parameters"]!;
        Assert.Equal("order-rows", (string?)said["dataSource"]);
        Same("""[ { "field": "code", "header": { "en": "Code", "fa": "کد" } }, { "field": "amount", "header": { "en": "Sum", "fa": "جمع" } } ]""", said["columns"]!.ToJsonString());
    }

    // ---- missing sections ----

    [Theory]
    [InlineData("model", "{ \"model\": { \"module\": \"m\", \"slug\": \"x\", \"titleField\": \"a\" }, \"fields\": [] }", "model", "{ \"titleField\": \"a\", \"fields\": [] }")]
    [InlineData("flow", "{ \"flow\": { \"slug\": \"x\", \"model\": \"x\" } }", "flow", "{ \"slug\": \"x\", \"model\": \"x\" }")]
    [InlineData("screen", "{ \"screen\": { \"module\": \"m\", \"slug\": \"x\", \"purpose\": \"list\" } }", "screen", "{ \"purpose\": \"list\" }")]
    [InlineData("module", "{ \"module\": { \"slug\": \"x\", \"enabled\": false } }", "module", "{ \"enabled\": false }")]
    public void A_missing_section_is_the_default(string kind, string payload, string head, string document)
    {
        var container = DefinitionSections.Expand(kind, "m.x", O(payload));
        Assert.Empty(container.Problems);
        var own = Assert.Single(container.Definitions);
        Assert.Equal((head, "m.x"), (own.Kind, own.Key));
        Same(document, own.PayloadJson);
    }

    [Theory]
    [InlineData("model", "{ \"pages\": {} }")]
    [InlineData("flow", "{ \"actors\": {} }")]
    [InlineData("screen", "{ \"screen\": { \"module\": \"m\", \"slug\": \"x\" }, \"pages\": { \"x\": { \"title\": { \"en\": \"C\", \"fa\": \"س\" }, \"payload\": { \"layout\": \"x\" } } } }")]
    [InlineData("module", "{ \"module\": { \"slug\": \"core\" }, \"contents\": { \"models\": [] } }")]
    public void A_container_without_a_head_of_its_own_gives_only_what_it_holds(string kind, string payload)
    {
        var container = DefinitionSections.Expand(kind, "m.x", O(payload));
        Assert.Empty(container.Problems);
        Assert.DoesNotContain(container.Definitions, d => d.Own);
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
    [InlineData("flow", "{ \"flow\": [] }", "/flow")]
    public void A_wrong_section_is_a_problem_at_its_pointer_never_dropped(string kind, string payload, string pointer)
        => Assert.Contains(DefinitionSections.Expand(kind, "m.x", O(payload)).Problems, p => p.Pointer == pointer);

    [Fact]
    public void A_key_another_source_holds_is_refused_with_that_source()
    {
        var owners = new Dictionary<(string Kind, string Key), string>();
        Assert.True(DefinitionSections.Claim(owners, "page", "kpi", "model/core/a.x.json", out _));
        Assert.False(DefinitionSections.Claim(owners, "page", "kpi", "screen/core/kpi.json", out var other));
        Assert.Equal("model/core/a.x.json", other);
        Assert.True(DefinitionSections.Claim(owners, "form", "kpi", "screen/core/kpi.json", out _));   // another kind
    }

    // ---- the shipped package: every head goes into its sections and comes back unchanged ----

    [Fact]
    public void Every_shipped_head_comes_back_unchanged_from_its_sections()
    {
        var checkedCount = 0;
        foreach (var head in DefinitionSections.ContainerKinds)
            foreach (var d in ShippedDefinitions.All(head))
            {
                var container = DefinitionSections.Expand(head, d.Key, Made(head, d.Key, d.Payload));
                Assert.True(container.Problems.Count == 0, $"{head} {d.Key}: " + string.Join("; ", container.Problems.Select(p => p.Pointer + " " + p.Message)));
                var own = Assert.Single(container.Definitions);
                Assert.Equal((head, d.Key), (own.Kind, own.Key));
                Assert.True(JsonNode.DeepEquals(d.Payload, JsonNode.Parse(own.PayloadJson)), $"{head} {d.Key}: {own.PayloadJson}");
                checkedCount++;
            }
        Assert.True(checkedCount > 100, "the package was read: " + checkedCount);
    }

    // ---- SCRUM-1250 (N4): flow timers and model singleton, reminders and search have their rows ----

    [Theory]
    [InlineData("model", "m.x", "{ \"fields\": [ { \"slug\": \"a\", \"type\": \"text\" } ], \"singleton\": true, \"reminders\": [ { \"field\": \"a\", \"days\": 3 } ], \"search\": { \"fields\": [ \"a\" ] } }")]
    [InlineData("flow", "m.x", "{ \"slug\": \"x\", \"model\": \"x\", \"statuses\": [ { \"slug\": \"fresh\", \"initial\": true } ], \"transitions\": [], \"timers\": [ { \"where\": { \"a\": \"x\" }, \"age\": { \"setting\": \"S\", \"unit\": \"days\" }, \"transition\": \"t\" } ] }")]
    public void The_new_rows_come_back_from_their_sections_and_an_edit_goes_back_in(string head, string key, string document)
    {
        var (kind, sectioned) = (head, Made(head, key, O(document)));
        Assert.Empty(DefinitionSections.Unread(kind, sectioned));   // each of them is read
        var container = DefinitionSections.Expand(kind, key, sectioned);
        Assert.Empty(container.Problems);
        var own = Assert.Single(container.Definitions);
        Same(document, own.PayloadJson);
        if (head == "model")
        {
            Assert.True((bool?)sectioned["model"]!["singleton"] == true);
            Assert.NotNull(sectioned["reminders"]);
            Assert.NotNull(sectioned["search"]);
        }
        else Assert.NotNull(sectioned["timers"]);

        var edited = O(own.PayloadJson);
        if (head == "model") edited["search"] = O("{ \"fields\": [ \"a\", \"b\" ] }");
        else edited["timers"] = JsonNode.Parse("[ { \"where\": { \"a\": \"y\" }, \"age\": { \"setting\": \"S\", \"unit\": \"days\" }, \"transition\": \"t\" } ]");
        var next = O(sectioned.ToJsonString());
        Assert.Null(DefinitionSections.Replace(kind, next, own, edited));
        Same(edited.ToJsonString(), Assert.Single(DefinitionSections.Expand(kind, key, next).Definitions).PayloadJson);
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
            foreach (var file in ShippedDefinitions.Keys(kind))
            {
                var payload = (JsonObject)JsonNode.Parse(ShippedDefinitions.ContainerText(kind, file))!["payload"]!;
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

    private static IDefinitionPart[] Kinds()
    {
        var registry = new PemsComponentRegistry();
        return ShippedKinds.Build(registry, new ComponentManifestCatalog(registry));
    }

    private FileDefinitionStore Store() => new(Kinds(), new DefinitionLimits(), new DefinitionFileOptions { Folder = _folder, FailOnInvalid = false, Watch = false });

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

    /// <summary>The admin change-set model, holding the shipped page kpi and the first shipped data source (each valid by its kind).</summary>
    private static (JsonObject Container, string SourceKey) AdminContainer()
    {
        var container = Made("model", "admin.change-set", ShippedDefinitions.Payload("model", "admin.change-set"));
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
    public async Task The_loader_serves_each_part_and_the_head_by_kind_and_key()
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
    }

    [Fact]
    public void A_part_that_two_files_hold_is_a_start_problem()
    {
        var (container, _) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        Write("screen", "kpi", Envelope("screen", "kpi", DefinitionSections.ScreenOf("page", "kpi", ShippedDefinitions.Payload("page", "kpi"))!));
        using var store = Store();
        Assert.Contains(store.Problems, p => p.File == "screen/core/kpi.json" && p.Message.Contains("model/core/admin.change-set.json", StringComparison.Ordinal));
        Assert.Throws<InvalidOperationException>(() => new FileDefinitionStore(Kinds(), new DefinitionLimits(), new DefinitionFileOptions { Folder = _folder, Watch = false }));
    }

    [Fact]
    public void A_part_its_kind_refuses_is_a_problem_at_its_place_in_the_file()
    {
        var (container, _) = AdminContainer();
        container["pages"]!["kpi"]!["payload"] = new JsonObject { ["regions"] = "not-an-object" };
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        using var store = Store();
        Assert.Contains(store.Problems, p => p.Pointer.StartsWith("/payload/pages/kpi/payload", StringComparison.Ordinal));
        Assert.Empty(store.All);   // an invalid container gives nothing, as an invalid file does
    }

    [Fact]
    public void The_seeder_checks_the_package_and_answers_its_parts()
    {
        var (container, sourceKey) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        var package = SystemDefinitionSeeder.CheckPackage(Kinds(), new DefinitionLimits(), _folder);
        Assert.Equal(new[] { "data-source", "model", "page" }, package.Select(d => d.Kind).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(sourceKey, Assert.Single(package, d => d.Kind == "data-source").Key);
    }

    [Fact]
    public void The_shipped_file_reader_finds_a_part_and_the_head()
    {
        var (container, _) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));

        var page = ShippedDefinitionFiles.OfKind(_folder, "page").Single(d => d.Key == "kpi");
        Assert.Equal("page", (string?)page.Envelope["kind"]);
        Same(ShippedDefinitions.Load("page", "kpi")["payload"]!.ToJsonString(), page.PayloadJson);
        Assert.Contains(ShippedDefinitionFiles.OfKind(_folder, "model"), d => d.Key == "admin.change-set");
    }

    [Fact]
    public void The_admin_bootstrap_reads_the_head_of_an_admin_model()
    {
        var (container, _) = AdminContainer();
        Write("model", "admin.change-set", Envelope("model", "admin.change-set", container));
        var model = Assert.Single(AdminModule.ShippedModels(_folder));
        Assert.Equal("admin.change-set", model.Key);
        Same(ShippedDefinitions.Payload("model", "admin.change-set").ToJsonString(), model.PayloadJson);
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
    public void SCRUM_1315_the_index_serves_the_parts_of_stored_rows_and_never_a_screen_that_only_holds_them()
    {
        var screen = new JsonObject { ["forms"] = new JsonObject { ["f1"] = Entry("""{"id":"f1"}""") } };
        var index = DefinitionSectionIndex.Build([new StoredContainer("screen", "m.s", "core", 3, screen.ToJsonString(), """{"en":"S","fa":"ص"}""")]);
        var held = index.Find("form", "f1");
        Assert.NotNull(held);
        Same("""{"id":"f1"}""", held!.Definition.PayloadJson);
        Assert.Equal(("screen", "m.s", false), (held.ContainerKind, held.ContainerKey, held.SameRow));
        Assert.True(index.IsContainer("screen", "m.s"));
        Assert.Null(index.Find("screen", "m.s"));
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

        // the same for a screen that moved to another key: read last, the old one gives nothing
        index = DefinitionSectionIndex.Build([old, old with { Key = "z.lines" }], last: new HashSet<(string, string, string)> { ("core", "screen", "m.lines") });
        Assert.All(index.All, h => Assert.Equal("z.lines", h.ContainerKey));
    }

    [Fact]
    public void SCRUM_1315_an_edited_document_put_back_into_its_definition_reads_back_as_edited()
    {
        const string kind = "model", key = "hr.employee";
        var payload = Made(kind, key, O("""{"titleField":"name","fields":[{"name":"name"}],"permissions":{"read":"R"},"rules":[]}"""));
        payload["forms"] = new JsonObject { ["hr.employee.new"] = Entry("""{"id":"a"}""") };
        var head = DefinitionSections.Head(kind, key, payload)!;
        var edited = O(head.PayloadJson);
        edited["titleField"] = "code";
        edited.Remove("rules");
        edited["search"] = O("""{"fields":["code"]}""");
        Assert.Null(DefinitionSections.Replace(kind, payload, head, edited));
        Same(edited.ToJsonString(), DefinitionSections.Head(kind, key, payload)!.PayloadJson);

        // a member: its payload is replaced, its title stays; the designers' edit goes the same way
        Assert.Null(DefinitionSections.Edit(kind, key, payload, "form", "hr.employee.new", form => { form["id"] = "b"; return null; }));
        Same("""{"id":"b"}""", payload["forms"]!["hr.employee.new"]!["payload"]!.ToJsonString());
        Assert.Equal("Old", payload["forms"]!["hr.employee.new"]!["title"]!["en"]!.GetValue<string>());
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
        const string kind = "model", key = "m.x";
        var before = Made(kind, key, O("""{"titleField":"badge","fields":[{"name":"badge"}]}"""));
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
        static JsonObject Module(string enabled, string settings) => O($$$"""{"module":{"slug":"m","enabled":{{{enabled}}}},"settings":{{{settings}}}}""");
        var up = DefinitionMembers.Upgrade("module", "m", Module("true", """{"old":1}"""), Module("false", """{"old":1}"""), Module("true", """{"new":2}"""))!;
        Same("""{"enabled":false,"settings":{"new":2}}""", DefinitionSections.Head("module", "m", O(up.PayloadJson))!.PayloadJson);
        Assert.Equal(["module m"], up.Kept);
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
