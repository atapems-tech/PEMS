using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-590: the menu as a definition: the feed is validated when it is loaded and becomes the records the sidebar sync takes; no code and no controller for a new page in the menu.</summary>
public sealed class MenuDefinitionsTests
{
    private static readonly MenuDefinitionKind Kind = new();

    private const string Feed = """
        { "items": [
            { "key": "stock", "kind": "section", "order": 400, "title": { "en": "Stock", "fa": "موجودی" }, "icon": "bi-box", "rule": "Always" },
            { "key": "stock.list", "parent": "stock", "kind": "link", "order": 410, "title": { "en": "Stock list", "fa": "فهرست موجودی" }, "icon": "bi-list", "rule": "Perm:Stock.View", "page": "stock.list" },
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
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T" } ] }""", "/items/0/rule", "invalid-rule")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Whenever:Now" } ] }""", "/items/0/rule", "invalid-rule")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always" } ] }""", "/items/0/page", "target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always", "page": "p", "form": "f" } ] }""", "/items/0/page", "target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always", "url": "//evil.example/x" } ] }""", "/items/0/url", "invalid-target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "link", "order": 1, "titleKey": "T", "rule": "Always", "url": "https://evil.example/x" } ] }""", "/items/0/url", "invalid-target")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "page": "p" } ] }""", "/items/0/page", "target")]
    [InlineData("""{ "items": [ { "key": "a", "parent": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always" } ] }""", "/items/0/parent", "invalid-key")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "color": "red" } ] }""", "/items/0/color", "unknown-property")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "activeControllers": "Work Order" } ] }""", "/items/0/activeControllers", "wrong-type")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "activeArea": "a/b" } ] }""", "/items/0/activeArea", "wrong-type")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always" } ], "visibility": { "modules": [ { "key": "M", "titleKey": "M" } ], "items": [ { "module": "X", "key": "I", "titleKey": "I" } ] } }""", "/visibility/items/0/module", "invalid-key")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always" } ], "visibility": { "modules": [ { "key": "M" } ] } }""", "/visibility/modules/0/titleKey", "required")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always" } ], "visibility": { "groups": [] } }""", "/visibility/groups", "unknown-property")]
    [InlineData("""{ "items": [ { "key": "a", "kind": "section", "order": 1, "titleKey": "T", "rule": "Always", "hidden": "yes" } ] }""", "/items/0/hidden", "wrong-type")]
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
        Assert.Equal((NavigationMenuItemKinds.Link, "stock", "/p/stock.list", "Perm:Stock.View"), (page.Kind, page.ParentKey, page.ExternalPath, page.VisibilityRule));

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

    // B12 (SCRUM-1114, audit G10): the sidebar's active matching and the visibility catalogue are data
    [Fact]
    public void A_menu_item_carries_the_route_names_and_the_area_that_mark_it_active()
    {
        const string payload = """{ "items": [ { "key": "sec", "kind": "section", "order": 1, "titleKey": "S", "rule": "Always", "activeControllers": "WorkOrder,Permit", "activeArea": "Admin" } ] }""";
        Assert.Empty(Validate(payload));
        var item = MenuDefinitions.From([new PublishedDefinition("menu", "m", "core", 1, payload, "h")]).Single();
        Assert.Equal(("WorkOrder,Permit", "Admin"), (item.ExtraActiveControllers, item.ActiveArea));
    }

    [Fact]
    public void The_visibility_block_is_read_in_order_and_does_not_become_sidebar_items()
    {
        const string payload = """{ "items": [ { "key": "sec", "kind": "section", "order": 1, "titleKey": "S", "rule": "Always" } ], "visibility": { "modules": [ { "key": "Cmms", "titleKey": "CmmsIntegration" }, { "key": "Ops", "titleKey": "Operations" } ], "items": [ { "module": "Cmms", "key": "Equipment", "resource": null, "titleKey": "Equipment" }, { "module": "Cmms", "key": "WorkOrder", "resource": "WorkOrder", "titleKey": "Work Order", "subgroup": "Planning" } ] } }""";
        Assert.Empty(Validate(payload));
        var catalog = MenuVisibilityCatalog.From(payload);
        Assert.Equal(["Cmms", "Ops"], catalog.Modules.Select(m => m.Key));
        Assert.Equal([("Equipment", (string?)null, (string?)null), ("WorkOrder", "WorkOrder", "Planning")], catalog.Items.Select(i => (i.Key, i.Resource, i.Subgroup)));
        Assert.Single(MenuDefinitions.From([new PublishedDefinition("menu", "m", "core", 1, payload, "h")]));
    }

    [Fact]
    public void The_shipped_sidebar_is_the_menu_definition_and_the_visibility_catalogue_reads_it()
    {
        var all = NavigationMenuDefaults.All;
        Assert.Equal(122, all.Count);
        Assert.Contains(all, i => i.Key == "sec.admin" && i.ActiveArea == "Admin");
        Assert.Contains(all, i => i.Key == "cmms.workorder" && i.ExtraActiveControllers == "WorkOrder" && i.BadgeKey == NavigationBadges.WorkOrdersOpen && i.ExternalPath == "/p/work-orders");
        Assert.Contains(all, i => i.Key == "admin.hangfire" && i.OpenInNewTab && i.ExternalPath == "/hangfire");
        Assert.Equal(12, PEMS.Web.Security.NavigationCatalog.ModuleKeys.Length);
        Assert.Equal(26, PEMS.Web.Security.NavigationCatalog.CmmsIntegrationItemOrder.Length);
        Assert.Equal(["MaintenanceStrategy", "MaintenancePlan", "CmmsOperations", "MaintenanceCalendar"], PEMS.Web.Security.NavigationCatalog.CmmsMaintenancePlanningSubgroupItemKeys);
        Assert.Equal("Warehouse", PEMS.Web.Security.NavigationCatalog.ModuleDisplayLocalizationKey["Inventory"]);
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
    public async Task A_menu_without_hidden_maps_and_syncs_exactly_as_before()
    {
        // B12 (SCRUM-1142): "hidden" is additive; a feed that does not name it gives the same records, and the sync inserts every row switched on
        var items = MenuDefinitions.From([new PublishedDefinition("menu", "m", "core", 1, Feed, "h")]);
        Assert.Equal(4, items.Count);
        Assert.All(items, i => Assert.False(i.HiddenByDefault));
        Assert.DoesNotContain(NavigationMenuDefaults.All, i => i.HiddenByDefault);   // the product sidebar ships nothing hidden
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
    [InlineData("supply")]
    public void The_module_menus_ship_with_their_root_section_hidden_until_the_owner_decides(string module)
    {
        // B12 (SCRUM-1142): the sidebar is the only sidebar now; the eight module menus keep today's look (not shown) until SCRUM-1143 is decided
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System", "menu", "core"))) dir = dir.Parent;
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "PEMS.Persistence", "Definitions", "System", "menu", "core", module + "-menu.json")))!;
        var payload = json["payload"]!.ToJsonString();
        var items = MenuDefinitions.From([new PublishedDefinition("menu", module + "-menu", "core", 1, payload, "h")]);
        Assert.All(items.Where(i => i.ParentKey == null), i => Assert.True(i.HiddenByDefault, i.Key));
        Assert.All(items.Where(i => i.ParentKey != null), i => Assert.False(i.HiddenByDefault, i.Key));
    }
}
