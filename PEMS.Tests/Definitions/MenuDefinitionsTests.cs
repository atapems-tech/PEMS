using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-590: the menu as a definition: the feed is validated when it is loaded and becomes the records the sidebar sync takes; no code and no controller for a new page in the menu.</summary>
public sealed class MenuDefinitionsTests
{
    [Theory]
    [InlineData("/menu", "b,a")]
    [InlineData("/menu/links/0", "a,b")]
    public void A_place_beside_a_list_of_places_becomes_one_of_them(string pointer, string expected)
    {
        var model = (JsonObject)JsonNode.Parse("""{ "menu": { "in": "a", "order": 5, "links": [ { "in": "b" } ] } }""")!;
        MenuSection.Join(model, pointer);
        var section = (JsonObject)model["menu"]!;
        Assert.Equal("links", Assert.Single(section).Key);
        Assert.Equal(expected, string.Join(",", ((JsonArray)section["links"]!).Select(l => (string?)l!["in"])));
    }

    private static readonly MenuDefinitionPart Kind = new();

    private const string Feed = """
        { "items": [
            { "key": "stock", "kind": "section", "order": 400, "title": { "en": "Stock", "fa": "موجودی" }, "icon": "bi-box", "rule": "Always" },
            { "key": "stock.list", "parent": "stock", "kind": "link", "order": 410, "title": { "en": "Stock list", "fa": "فهرست موجودی" }, "icon": "bi-list", "permission": "Stock.View|Stock.Edit", "page": "stock.list" },
            { "key": "stock.new", "parent": "stock", "kind": "link", "order": 420, "titleKey": "New stock", "rule": "Perm:Stock.Create & Flag:Replenishment", "form": "stock.new", "newTab": true },
            { "key": "stock.help", "parent": "stock", "kind": "link", "order": 430, "title": { "en": "Help", "fa": "راهنما" }, "rule": "Role:Admin | Always", "url": "/Help/Stock" }
        ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string payload) => Kind.Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_good_feed_is_valid_and_its_links_are_references_to_the_pages_and_forms_they_open()
    {
        Assert.Empty(Validate(Feed));
        var refs = Kind.References(Feed);
        Assert.Equal([("page", "stock.list"), ("form", "stock.new")], refs.Select(r => (r.ToKind, r.ToKey)));
    }

    [Theory]
    [InlineData("""{ "items": [] }""", "/items", "required")]
    [InlineData("""{ "items": [ { "key": "A B", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always" } ] }""", "/items/0/key", "invalid-key")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always" }, { "key": "a", "kind": "section", "order": 2, "titleKey": "T", "rule": "Always" } ] }""", "/items/1/key", "duplicate")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "tile", "order": 1, "titleKey": "T", "rule": "Always" } ] }""", "/items/0/kind", "unknown-kind")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": -1, "titleKey": "T", "rule": "Always" } ] }""", "/items/0/order", "range")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "rule": "Always" } ] }""", "/items/0/title", "required")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "title": { "en": "T" }, "rule": "Always" } ] }""", "/items/0/title", "missing-translation")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "icon": "fa-box" } ] }""", "/items/0/icon", "invalid-icon")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always" } ] }""", "/items/0/page", "target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always", "page": "p", "form": "f" } ] }""", "/items/0/page", "target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always", "url": "//evil.example/x" } ] }""", "/items/0/url", "invalid-target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always", "url": "https://evil.example/x" } ] }""", "/items/0/url", "invalid-target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "page": "p" } ] }""", "/items/0/page", "target")]
    [InlineData("""{ "items": [ { "key": "a", "parent": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always" } ] }""", "/items/0/parent", "invalid-key")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "color": "red" } ] }""", "/items/0/color", "unknown-property")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "hidden": "yes" } ] }""", "/items/0/hidden", "wrong-type")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "page": "p", "permission": "View" } ] }""", "/items/0/permission", "invalid-rule")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "page": "p", "roles": "Clerk" } ] }""", "/items/0/roles", "wrong-type")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "page": "p", "roles": [ "Clerk" ], "permission": "A.View" } ] }""", "/items/0/roles", "overlap")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "model": "Shop Order" } ] }""", "/items/0/model", "invalid-target")]
    public void A_bad_feed_is_refused_with_the_item_and_the_reason(string payload, string pointer, string code)
        => Assert.Contains(Validate(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void The_feed_becomes_the_records_the_sidebar_sync_takes_with_titles_targets_and_the_visibility_rule()
    {
        var published = new PublishedDefinition("menu", "stock", "core", 1, Feed, "h");
        var items = MenuDefinitions.From([published]).ToDictionary(i => i.Key);
        Assert.Equal(4, items.Count);

        var section = items["stock"];
        Assert.Equal((NavigationMenuItemKinds.Section, 400, "bi-box", "Always", (string?)null), (section.Kind, section.SortOrder, section.Icon, section.VisibilityRule, section.ExternalPath));
        Assert.Equal(("Stock", "موجودی", "Stock"), (section.TitleEn, section.TitleFa, section.TitleKey));

        var page = items["stock.list"];
        Assert.Equal((NavigationMenuItemKinds.Link, "stock", "/p/stock.list", "Perm:Stock.View|Perm:Stock.Edit"), (page.Kind, page.ParentKey, page.ExternalPath, page.VisibilityRule));

        var form = items["stock.new"];
        Assert.Equal(("/f/stock.new", true, "New stock", "Perm:Stock.Create & Flag:Replenishment"), (form.ExternalPath, form.OpenInNewTab, form.TitleKey, form.VisibilityRule));
        Assert.Null(form.TitleEn);                                                          // a titleKey item has no shipped titles: the localization key is the title

        Assert.Equal("/Help/Stock", items["stock.help"].ExternalPath);
    }

    [Fact]
    public void Several_menu_definitions_are_read_in_a_stable_order_so_the_sync_is_repeatable()
    {
        var a = new PublishedDefinition("menu", "b-second", "core", 1, """{ "items": [ { "key": "b", "kind": "section", "order": 2, "titleKey": "B", "rule": "Always" } ] }""", "h2");
        var b = new PublishedDefinition("menu", "a-first", "core", 1, """{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "A", "rule": "Always" } ] }""", "h1");
        Assert.Equal(["a", "b"], MenuDefinitions.From([a, b]).Select(i => i.Key));
        Assert.Equal(["a", "b"], MenuDefinitions.From([b, a]).Select(i => i.Key));
    }

    [Fact]
    public void A_place_of_a_model_or_a_screen_is_served_as_a_link_and_a_module_menu_with_the_same_key_wins()
    {
        SectionedDefinition Held(string kind, string key, string container) => MenuSection.Read(kind, key, (JsonObject)JsonNode.Parse(container)!, new List<DefinitionFieldError>())!;
        var list = Held("model", "shop.item", """{ "model": {}, "menu": { "in": "shop", "order": 3, "icon": "bi-box" } }""");
        Assert.Equal(("menu", "shop.item-model-menu", "/menu"), (list.Kind, list.Key, list.Pointer));
        var links = Held("screen", "shop.board", """{ "pages": { "shop-board": {} }, "menu": { "links": [ { "in": "shop", "order": 1, "roles": [ "Clerk", "Keeper" ] }, { "order": 2, "key": "shop-help", "url": "/Help/Shop", "title": { "en": "Help", "fa": "راهنما" } } ] } }""");
        Assert.Equal("/menu/links", links.Pointer);
        Assert.All(new[] { list, links }, h => Assert.Empty(Validate(h.PayloadJson)));
        PublishedDefinition Published(string key, string payload) => new("menu", key, "core", 1, payload, "h");
        var items = MenuDefinitions.From([Published(list.Key, list.PayloadJson), Published(links.Key, links.PayloadJson),
            Published("shop-menu", """{ "items": [ { "key": "shop-board", "kind": "link", "order": 7, "page": "shop-board", "title": { "en": "Mine", "fa": "Mine" } } ] }""")]).ToDictionary(i => i.Key);
        Assert.Equal(("shop", "/shop/item", "Always", "bi-box"), (items["shop.item"].ParentKey, items["shop.item"].ExternalPath, items["shop.item"].VisibilityRule, items["shop.item"].Icon));
        Assert.Equal((7, "Mine", "Role:Clerk|Role:Keeper"), (items["shop-board"].SortOrder, items["shop-board"].TitleEn, items["shop-board"].VisibilityRule));
        Assert.Equal(((string?)null, "/Help/Shop"), (items["shop-help"].ParentKey, items["shop-help"].ExternalPath));
    }

    [Theory]
    [InlineData("""{ "model": {}, "menu": { "in": "shop", "order": 3, "icon": "bi-box" } }""")]
    [InlineData("""{ "model": {}, "menu": { "links": [ { "in": "shop", "order": 3, "page": "shop-a" }, { "in": "shop", "order": 4, "key": "b", "page": "shop-b", "hidden": true } ] } }""")]
    public void The_places_of_a_model_round_trip_through_their_menu_definition(string container)
    {
        var node = (JsonObject)JsonNode.Parse(container)!;
        var before = Canon(node["menu"]);
        var held = MenuSection.Read("model", "shop.item", node, new List<DefinitionFieldError>())!;
        Assert.Null(MenuSection.Replace("model", held, node, (JsonObject)JsonNode.Parse(held.PayloadJson)!));
        Assert.Equal(before, Canon(node["menu"]));
        Assert.NotNull(MenuSection.Replace("model", held, node, (JsonObject)JsonNode.Parse("""{ "items": [ { "key": "x", "kind": "section", "order": 1 } ] }""")!));
    }

    [Fact]
    public async Task An_item_shipped_hidden_is_inserted_switched_off_and_then_belongs_to_the_administrator()
    {
        // B12 (SCRUM-1142): "hidden" puts the row in switched off on its first sync; the sidebar skips it (and its children) until an administrator shows it
        const string payload = """
            { "items": [
                { "key": "mod", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "hidden": true },
                { "key": "mod.list", "parent": "mod", "kind": "link", "order": 1, "titleKey": "L", "rule": "Always", "page": "mod-list" },
                { "key": "other", "kind": "section", "order": 2, "titleKey": "O", "rule": "Always", "hidden": false },
                { "key": "shown", "kind": "section", "order": 3, "titleKey": "S", "rule": "Always", "hidden": true }
            ] }
            """;
        Assert.Empty(Validate(payload));
        var items = MenuDefinitions.From([new PublishedDefinition("menu", "m", "core", 1, payload, "h")]);
        Assert.True(items.Single(i => i.Key == "mod").HiddenByDefault);
        Assert.False(items.Single(i => i.Key == "mod.list").HiddenByDefault);
        Assert.False(items.Single(i => i.Key == "other").HiddenByDefault);

        var ctx = PEMS.Tests.TestSupport.PemsDbContextFactory.CreateInMemory("MenuHidden_" + Guid.NewGuid());
        // a row that already exists active (synced before "hidden" was shipped) is never switched off
        ctx.NavigationMenuItems.Add(new NavigationMenuItem { Key = "shown", Kind = "section", SortOrder = 3, TitleKey = "S", VisibilityRule = "Always", IsActive = true, IsSystem = true, CreatedDate = DateTime.Now });
        await ctx.SaveChangesAsync();
        var menu = new PEMS.Persistence.Services.NavigationMenuService(ctx, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        await menu.SyncDefaultsAsync(items);
        Assert.False(ctx.NavigationMenuItems.Single(i => i.Key == "mod").IsActive);
        Assert.True(ctx.NavigationMenuItems.Single(i => i.Key == "mod.list").IsActive);
        Assert.True(ctx.NavigationMenuItems.Single(i => i.Key == "other").IsActive);
        Assert.True(ctx.NavigationMenuItems.Single(i => i.Key == "shown").IsActive);
        var shownMenu = await menu.GetMenuAsync();
        Assert.DoesNotContain(shownMenu, i => i.Key == "mod");
        Assert.Contains(shownMenu, i => i.Key == "shown");

        // the administrator shows it; a later sync does not switch it off again
        ctx.NavigationMenuItems.Single(i => i.Key == "mod").IsActive = true;
        await ctx.SaveChangesAsync();
        await menu.SyncDefaultsAsync(items);
        Assert.True(ctx.NavigationMenuItems.Single(i => i.Key == "mod").IsActive);
    }

    [Fact]
    public async Task A_menu_without_hidden_shows_every_entry()
    {
        // B12 (SCRUM-1142): "hidden" is additive; a feed that does not name it gives the same records, and the sync inserts every row switched on
        var items = MenuDefinitions.From([new PublishedDefinition("menu", "m", "core", 1, Feed, "h")]);
        Assert.Equal(4, items.Count);
        Assert.All(items, i => Assert.False(i.HiddenByDefault));
        var ctx = PEMS.Tests.TestSupport.PemsDbContextFactory.CreateInMemory("MenuNoHidden_" + Guid.NewGuid());
        var menu = new PEMS.Persistence.Services.NavigationMenuService(ctx, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        await menu.SyncDefaultsAsync(items);
        Assert.All(ctx.NavigationMenuItems.ToList(), r => Assert.True(r.IsActive, r.Key));
        Assert.Equal(items.Select(i => i.Key).OrderBy(k => k), (await menu.GetMenuAsync()).Select(i => i.Key).OrderBy(k => k));
    }

    [Theory]
    [InlineData("corp-strategy")]
    [InlineData("erm")]
    [InlineData("indicators")]
    [InlineData("km")]
    [InlineData("maturity")]
    [InlineData("productivity")]
    [InlineData("services")]
    [InlineData("sourcing")]
    public void The_module_menus_ship_with_their_root_section_hidden_until_the_owner_decides(string module)
    {
        // B12 (SCRUM-1142): the eight module menus keep today's look (not shown) until SCRUM-1143 is decided
        Assert.True(PEMS.Tests.TestSupport.ShippedMenu.All.Single(i => i.Key == module).HiddenByDefault);
        Assert.All(PEMS.Tests.TestSupport.ShippedMenu.Under(module), i => Assert.False(i.HiddenByDefault, i.Key));
    }

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    [Fact]
    public async Task A_model_without_a_place_has_no_link_and_a_link_to_a_page_that_is_not_published_is_left_out()
    {
        var model = new PublishedDefinition("model", "survey.question", "core", 1, "{}", "h1", """{ "fa": "Porsesh", "en": "Question" }""");
        var menu = new PublishedDefinition("menu", "survey.question-model-menu", "core", 1, """
            { "items": [ { "key": "q", "kind": "link", "order": 1, "model": "survey.question" }, { "key": "gone", "kind": "link", "order": 2, "page": "survey-gone" } ] }
            """, "w1");
        Assert.Empty(await SidebarMenuSync.ItemsAsync(new Store(model), null));
        var link = Assert.Single(await SidebarMenuSync.ItemsAsync(new Store(model, menu), null));
        Assert.Equal(("q", "/survey/question", "Question", "Porsesh"), (link.Key, link.ExternalPath, link.TitleEn, link.TitleFa));

        // SCRUM-1455: the items before a publish: the old menu, with the old title of a target whose title it changed
        var was = new ChangedDefinition("model", "survey.question", new("model", "survey.question", "{}", """{ "fa": "Ghadim", "en": "Old" }""", null, 1, ""), new("model", "survey.question", "{}", model.TitleJson, null, 2, ""));
        Assert.Equal(("Old", "Ghadim"), Assert.Single(await SidebarMenuSync.ItemsAsync(new Store(model, menu), null, undo: [was])) is var old ? (old.TitleEn, old.TitleFa) : default);
        var added = new ChangedDefinition("menu", menu.Key, null, new("menu", menu.Key, menu.PayloadJson, null, null, 1, ""));
        Assert.Empty(await SidebarMenuSync.ItemsAsync(new Store(model, menu), null, undo: [added]));
    }

    /// <summary>The JSON with every object's properties in name order (the order is not part of the menu).</summary>
    private static string Canon(JsonNode? node) => node switch
    {
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => System.Text.Json.JsonSerializer.Serialize(p.Key) + ":" + Canon(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Canon)) + "]",
        null => "null",
        _ => node.ToJsonString(),
    };

    [Fact]
    public void The_menu_section_of_a_module_round_trips_through_its_menu_definition()
    {
        // SCRUM-1250 (N1): the editor saves the menu document back into the section: the defaults of the place stay unwritten, the section's own properties stay
        var container = (JsonObject)JsonNode.Parse("""
            { "module": { "slug": "shop" },
              "menu": { "order": 5, "title": { "en": "Shop", "fa": "Forushgah" }, "icon": "bi-cart", "hidden": true, "servedAs": "shop-links-menu", "linkSuffix": "-link",
                        "menuTitle": { "en": "Shop menu", "fa": "Menu" },
                        "items": [ { "order": 1, "page": "shop-orders", "title": { "en": "Orders", "fa": "Sefaresh" } },
                                   { "order": 2, "kind": "subheading", "key": "shop-sub", "title": { "en": "Sub", "fa": "Zir" } },
                                   { "order": 3, "key": "shop-x", "url": "/shop/x", "permission": "Shop.X", "title": { "en": "X", "fa": "Iks" } } ] } }
            """)!;
        var problems = new List<DefinitionFieldError>();
        var held = MenuSection.Read("module", "shop", container, problems)!;
        Assert.Empty(problems);
        Assert.Equal(("menu", "shop-links-menu", "/menu"), (held.Kind, held.Key, held.Pointer));
        Assert.Empty(Validate(held.PayloadJson));
        var items = MenuDefinitions.From([new PublishedDefinition("menu", held.Key, "core", 1, held.PayloadJson, "h")]);
        Assert.Equal(["shop", "shop-orders-link", "shop-sub", "shop-x"], items.Select(i => i.Key));
        Assert.Equal(("shop", "Always", "/p/shop-orders"), (items[1].ParentKey, items[1].VisibilityRule, items[1].ExternalPath));
        Assert.Equal(("Subheading", "Perm:Shop.X"), (items[2].Kind, items[3].VisibilityRule));
        Assert.True(items[0].HiddenByDefault);

        var before = Canon(container["menu"]);
        Assert.Null(MenuSection.Replace("module", held, container, (JsonObject)JsonNode.Parse(held.PayloadJson)!));
        Assert.Equal(before, Canon(container["menu"]));
        // the pointers of a problem in the menu document are those of the section
        Assert.Equal("/menu/items/1/title", held.At("/items/2/title"));
        Assert.Equal("/menu/icon", held.At("/items/0/icon"));
        // the first item is the module's section; a property of a link on the section is refused
        Assert.NotNull(MenuSection.Replace("module", held, container, (JsonObject)JsonNode.Parse("""{ "items": [ { "key": "other", "kind": "section" } ] }""")!));
        Assert.NotNull(MenuSection.Replace("module", held, container, (JsonObject)JsonNode.Parse("""{ "items": [ { "key": "shop", "kind": "section", "url": "/x" } ] }""")!));
    }
}
