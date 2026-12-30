using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.Api;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Navigation;
using PEMS.Web.Services;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-1387: the side menu is worked out from the definitions and the rights of the reader. A synthetic shop: a module with two submenus, a screen with a right of its own, a model whose page has
/// no right but reads a guarded source, a page open to everyone. Hidden is not refused and shown is not allowed: only the check of the page decides, the menu asks it.
/// </summary>
public sealed class MenuVisibilityTests
{
    private const string Module = """
        { "module": { "slug": "shop" },
          "menu": { "order": 10, "title": { "en": "Shop", "fa": "فروشگاه" }, "icon": "bi-cart",
                    "items": [ { "kind": "subheading", "key": "shop-stock", "order": 20, "title": { "en": "Stock", "fa": "انبار" } } ] } }
        """;

    private static string Screen(string page, string payload, string menu)
        => $$"""{ "screen": { "slug": "{{page}}" }, "menu": {{menu}}, "pages": { "{{page}}": { "version": 1, "title": { "en": "{{page}} en", "fa": "{{page}} fa" }, "payload": {{payload}} } } }""";

    private static string Model(string page, string right, string menu) => $$"""
        { "model": { "slug": "{{page}}" }, "menu": {{menu}},
          "pages": { "{{page}}": { "version": 1, "title": { "en": "{{page}} en", "fa": "{{page}} fa" }, "payload": { "layout": "list-page", "args": { "url": "/d/{{page}}-rows" } } } },
          "sources": { "{{page}}-rows": { "version": 1, "title": { "en": "Rows", "fa": "ردیف‌ها" }, "payload": { "kind": "grid", "provider": "rows", "permission": "{{right}}" } } } }
        """;

    private static readonly (string Kind, string Key, string Payload)[] Shop =
    [
        ("module", "shop", Module),
        ("screen", "shop.orders", Screen("shop-orders", """{ "layout": "list-page", "permission": "Order.View" }""", """{ "in": "shop", "order": 10, "icon": "bi-bag" }""")),
        ("model", "shop.item", Model("shop-items", "Item.View", """{ "in": "shop-stock", "order": 1 }""")),
        ("screen", "shop.help", Screen("shop-help", """{ "layout": "list-page" }""", """{ "in": "shop", "order": 90, "roles": [ "Clerk", "Auditor" ] }""")),
        ("screen", "shop.home", Screen("shop-home", """{ "layout": "list-page" }""", """{ "order": 1 }""")),
    ];

    private sealed class Store(List<PublishedDefinition> all) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => Task.FromResult(all.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishedDefinition>>(all.Where(d => d.Kind == kind).ToList());
    }

    private sealed class Rows : IGridDataProvider
    {
        public string Key => "rows";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct) => throw new InvalidOperationException("the menu reads no rows");
    }

    private sealed record Env(PEMSDbContext Db, NavigationMenuService Menu, MenuVisibility Visibility, DynamicSidebarBuilder Builder, IDefinitionAccess Access)
    {
        public async Task GrantAsync(string role, params string[] rights)
        {
            foreach (var right in rights)
            {
                var parts = right.Split('.');
                var permission = Db.Permissions.FirstOrDefault(p => p.ResourceName == parts[0] && p.ActionName == parts[1])
                    ?? Db.Permissions.Add(new Permission { Name = right, ResourceName = parts[0], ActionName = parts[1], IsActive = true, CreatedDate = DateTime.Now }).Entity;
                await Db.SaveChangesAsync();
                Db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = RoleId(role), PermissionId = permission.PermissionId, IsActive = true });
                await Db.SaveChangesAsync();
            }
        }

        public async Task SetAsync(string role, string entry, bool visible)
            => await new NavigationVisibilityOverrideService(Db).SetOverrideAsync(RoleId(role), entry, null, visible, null, "admin");

        private int RoleId(string role) => Db.Roles.Single(r => r.Name == role).Id;

        public async Task<string> SeesAsync(params string[] roles) => string.Join(' ', (await Visibility.KeysAsync(await Menu.GetMenuAsync(), roles)).Order(StringComparer.Ordinal));

        public async Task<List<SidebarNode>> BuildAsync(string path, params string[] roles)
        {
            var roots = await Builder.BuildAsync(roles, new SidebarRouteContext(null, "", "", path), i => i.ExternalPath, k => k);
            return roots.SelectMany(r => new[] { r }.Concat(r.Descendants())).ToList();
        }
    }

    private static async Task<Env> ShopAsync(params (string Kind, string Key, string Payload)[] more)
    {
        var published = new List<PublishedDefinition>();
        foreach (var (kind, key, payload) in Shop.Concat(more))
        {
            var container = DefinitionSections.Expand(kind, key, (JsonObject)JsonNode.Parse(payload)!);
            Assert.Empty(container.Problems);
            published.AddRange(container.Definitions.Select(d => new PublishedDefinition(d.Kind, d.Key, "core", 1, d.PayloadJson, "h", d.TitleJson ?? $$"""{ "en": "{{key}}", "fa": "{{key}}" }""")));
        }
        Assert.All(published.Where(d => d.Kind == "menu"), m => Assert.Empty(new MenuDefinitionPart().Validate(m.PayloadJson, new DefinitionLimits())));

        var store = new Store(published);
        var db = PemsDbContextFactory.CreateInMemory("MenuVisibility_" + Guid.NewGuid());
        foreach (var role in new[] { "Clerk", "Keeper", "Auditor" }) db.Roles.Add(new ApplicationRole(role) { NormalizedName = role.ToUpperInvariant() });
        await db.SaveChangesAsync();
        var access = new PermissionDefinitionAccess(new PermissionService(db, new AccessControlService(db)), new EfDefinitionGrantStore(db));
        var services = new ServiceCollection().AddSingleton<IDefinitionStore>(store).AddSingleton(new RecordModelRegistry(store)).AddSingleton(db).AddSingleton<IDefinitionAccess>(access).BuildServiceProvider();
        var menu = new NavigationMenuService(db, new MemoryCache(new MemoryCacheOptions()));
        await menu.SyncDefaultsAsync(await SidebarMenuSync.ItemsAsync(store, null), whole: true);
        var visibility = new MenuVisibility(new DefinitionPipeline(store, access, []), new DataSourceExecutor(store, access, [new Rows()]), store, access, new NavigationVisibilityOverrideService(db), db, services);
        return new Env(db, menu, visibility, new DynamicSidebarBuilder(menu, visibility), access);
    }

    [Fact]
    public async Task A_link_shows_with_the_right_of_its_page_or_of_a_source_it_reads_and_an_empty_submenu_is_not_shown()
    {
        var shop = await ShopAsync();
        Assert.Equal("shop-home", await shop.SeesAsync());                       // no role: only the page that is open to everyone
        Assert.Equal("shop-home", await shop.SeesAsync("Keeper"));
        await shop.GrantAsync("Keeper", "Item.View");
        Assert.Equal("shop shop-home shop-items shop-stock", await shop.SeesAsync("Keeper"));
        await shop.GrantAsync("Keeper", "Order.View");
        Assert.Equal("shop shop-home shop-items shop-orders shop-stock", await shop.SeesAsync("Keeper"));
        Assert.Equal("shop shop-help shop-home shop-items shop-orders shop-stock", await shop.SeesAsync(SystemRoles.SystemAdmin, "Auditor"));
    }

    [Fact]   // SCRUM-1428: the tables of a page stand in the models of their rows; one may show another
    public async Task A_page_whose_only_guarded_rows_stand_in_the_table_of_a_model_shows_for_who_may_read_them()
    {
        const string table = """
            { "model": { "slug": "note" },
              "components": {
                "note-rows": { "version": 1, "title": { "en": "Notes", "fa": "یادداشت‌ها" }, "payload": { "instances": [ { "id": "table", "component": "data-grid", "inputs": { "id": "notes", "url": "/d/note-rows${asked}" } } ] } },
                "note-panel": { "version": 1, "title": { "en": "Panel", "fa": "پنل" }, "payload": { "instances": [ { "id": "inner", "component": "def:note-rows", "inputs": {} } ] } } },
              "sources": { "note-rows": { "version": 1, "title": { "en": "Rows", "fa": "ردیف‌ها" }, "payload": { "kind": "grid", "provider": "rows", "permission": "Note.View" } } } }
            """;
        var page = """{ "layout": "list-page", "regions": { "content": [ { "id": "notes", "component": "def:note-panel", "inputs": {} } ] } }""";
        var shop = await ShopAsync(("model", "shop.note", table), ("screen", "shop.board", Screen("shop-board", page, """{ "order": 2 }""")));
        Assert.Equal("shop-home", await shop.SeesAsync("Keeper"));
        await shop.GrantAsync("Keeper", "Note.View");
        Assert.Equal("shop-board shop-home", await shop.SeesAsync("Keeper"));
    }

    [Fact]   // SCRUM-1428: the right may stand at the rows of the model instead of at the list
    public async Task A_list_that_is_always_empty_for_the_reader_shows_no_link_unless_the_page_has_something_open()
    {
        const string shelf = """
            { "model": { "slug": "shelf", "titleField": "name" }, "menu": { "order": 3 },
              "fields": [ { "slug": "name", "type": "text", "title": { "en": "Name", "fa": "نام" } } ],
              "access": { "everyone": [ "read" ], "rowAccess": { "default": "none", "rules": [ { "roles": [ "Keeper" ] } ] } },
              "pages": { "shelf": { "version": 1, "title": { "en": "Shelves", "fa": "قفسه‌ها" }, "payload": { "layout": "list-page", "args": { "url": "/d/shelf-rows" } } } },
              "sources": {
                "shelf-rows": { "version": 1, "title": { "en": "Rows", "fa": "ردیف‌ها" }, "payload": { "kind": "grid", "provider": "rows", "parameters": { "model": "shop.shelf" } } },
                "shelf-news": { "version": 1, "title": { "en": "News", "fa": "خبرها" }, "payload": { "kind": "grid", "provider": "rows" } } } }
            """;
        var desk = Screen("shop-desk", """{ "layout": "list-page", "args": { "url": "/d/shelf-rows", "news": "/d/shelf-news" } }""", """{ "order": 4 }""");
        var shop = await ShopAsync(("model", "shop.shelf", shelf), ("screen", "shop.desk", desk));
        Assert.Equal("shop-desk shop-home", await shop.SeesAsync());
        Assert.Equal("shelf shop-desk shop-home", await shop.SeesAsync("Keeper"));
    }

    [Fact]
    public async Task A_new_model_with_a_place_shows_with_its_own_title_without_any_other_change()
    {
        var shop = await ShopAsync(("model", "shop.box", Model("shop-boxes", "Box.View", """{ "in": "shop-stock", "order": 2, "icon": "bi-box" }""")));
        await shop.GrantAsync("Clerk", "Box.View");
        var node = (await shop.BuildAsync("/p/shop-boxes", "Clerk")).Single(n => n.Key == "shop-boxes");
        Assert.Equal(("/p/shop-boxes", "bi-box", true), (node.Href, node.Icon, node.IsActive));
        Assert.Contains(node.Title, new[] { "shop-boxes en", "shop-boxes fa" });
    }

    [Fact]
    public async Task What_an_administrator_hides_for_a_role_is_hidden_with_all_under_it_and_only_for_that_role()
    {
        var shop = await ShopAsync();
        await shop.GrantAsync("Clerk", "Item.View", "Order.View");
        await shop.GrantAsync("Keeper", "Item.View");
        await shop.SetAsync("Clerk", "shop-stock", false);
        Assert.Equal("shop shop-help shop-home shop-orders", await shop.SeesAsync("Clerk"));
        Assert.Contains("shop-items", await shop.SeesAsync("Clerk", "Keeper"));   // the other role still shows it
        Assert.True(await shop.Access.CanOpenAsync("Item.View", ["Clerk"]));       // hidden is not refused
    }

    [Fact]
    public async Task Show_lifts_the_own_condition_of_an_entry_and_never_the_check_of_its_page()
    {
        var shop = await ShopAsync();
        Assert.Contains("shop-help", await shop.SeesAsync("Clerk"));
        Assert.DoesNotContain("shop-help", await shop.SeesAsync("Keeper"));
        await shop.SetAsync("Keeper", "shop-help", true);
        await shop.SetAsync("Keeper", "shop-orders", true);
        Assert.Equal("shop shop-help shop-home", await shop.SeesAsync("Keeper"));
        Assert.DoesNotContain("shop-help", string.Join(' ', await shop.Visibility.KeysAsync(await shop.Menu.GetMenuAsync(), ["Keeper"], withOverrides: false)));
    }

    [Theory]
    [InlineData("Perm:Order.View", true)]
    [InlineData("Perm:Item.View|Perm:Order.View", true)]
    [InlineData("Perm:Item.View&Perm:Order.View", false)]
    [InlineData("Role:Clerk&Perm:Order.View", true)]
    [InlineData("Module:Shop", false)]                                             // a term nobody knows is false
    [InlineData("", false)]
    public async Task A_link_an_administrator_added_follows_its_own_condition(string rule, bool shown)
    {
        var shop = await ShopAsync();
        await shop.GrantAsync("Clerk", "Order.View");
        shop.Db.NavigationMenuItems.Add(new NavigationMenuItem { Key = "custom.a", Kind = NavigationMenuItemKinds.Link, TitleKey = "A", Controller = "Orders", Action = "Index", VisibilityRule = rule, IsActive = true });
        shop.Db.NavigationMenuItems.Add(new NavigationMenuItem { Key = "gone", Kind = NavigationMenuItemKinds.Link, TitleKey = "G", ExternalPath = "/p/gone", VisibilityRule = "Always", IsActive = true, IsSystem = true });
        await shop.Db.SaveChangesAsync();
        var keys = (await shop.SeesAsync("Clerk")).Split(' ');
        Assert.Equal(shown, keys.Contains("custom.a"));
        Assert.DoesNotContain("gone", keys);                                       // a shipped link to a page that is not there
    }

    [Fact]
    public async Task The_order_the_title_and_the_switch_of_an_administrator_are_drawn_and_stay_after_a_sync()
    {
        var shop = await ShopAsync();
        await shop.GrantAsync("Clerk", "Order.View", "Item.View");
        Assert.True((await shop.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "shop-orders", ParentKey = "shop-stock", TitleEn = "Mine", TitleFa = "مال من", Icon = "bi-star", IsActive = true })).Success);
        Assert.True((await shop.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "shop-items", ParentKey = "shop-stock", TitleEn = "Items", TitleFa = "کالا", IsActive = false })).Success);
        var shipped = shop.Db.NavigationMenuItems.Where(i => i.IsSystem).Select(i => i.Key).ToList();
        var again = new NavigationMenuItemDefinition("shop-orders", "shop", NavigationMenuItemKinds.Link, 10, "Orders", "bi-bag", "Always", ExternalPath: "/p/shop-orders", TitleEn: "Orders", TitleFa: "سفارش‌ها");
        await shop.Menu.SyncDefaultsAsync([again]);

        var nodes = await shop.BuildAsync("/", "Clerk");
        var orders = nodes.Single(n => n.Key == "shop-stock").Children.Single();
        Assert.Equal(("shop-orders", "bi-star"), (orders.Key, orders.Icon));
        Assert.Contains(orders.Title, new[] { "Mine", "مال من" });
        Assert.DoesNotContain(nodes, n => n.Key == "shop-items");
        Assert.Contains("shop-items", shipped);

        // SCRUM-1455: what a publish changed wins over the older change of the administrator; the rest of the row stays
        await shop.Menu.SyncDefaultsAsync([again with { TitleEn = "New orders", TitleFa = "سفارش‌های نو" }], before: [again]);
        var row = shop.Db.NavigationMenuItems.Single(i => i.Key == "shop-orders");
        Assert.Equal(("New orders", "سفارش‌های نو", "bi-star", "shop-stock", true), (row.TitleEn, row.TitleFa, row.Icon, row.ParentKey, row.IsActive));
        await shop.Menu.SyncDefaultsAsync([again with { HiddenByDefault = true, Icon = "bi-box" }], before: [again]);
        Assert.Equal(("New orders", "bi-box", false), (row.TitleEn, row.Icon, row.IsActive));
    }

    [Fact]
    public async Task What_a_role_shows_or_hides_is_told_for_a_user_in_the_language_of_the_reader()
    {
        var shop = await ShopAsync();
        await shop.SetAsync("Clerk", "shop-orders", true);
        await shop.SetAsync("Keeper", "shop-orders", false);
        var services = new ServiceCollection().AddLogging().AddSingleton(shop.Db);
        services.AddIdentityCore<ApplicationUser>().AddRoles<ApplicationRole>().AddEntityFrameworkStores<PEMSDbContext>();
        var identity = services.BuildServiceProvider();
        var users = identity.GetRequiredService<UserManager<ApplicationUser>>();
        var sara = new ApplicationUser { UserName = "sara" };
        Assert.True((await users.CreateAsync(sara)).Succeeded);
        Assert.True((await users.AddToRolesAsync(sara, ["Clerk", "Keeper"])).Succeeded);
        var page = new NavigationVisibilityPageService(shop.Menu, shop.Visibility, new NavigationVisibilityOverrideService(shop.Db),
            identity.GetRequiredService<RoleManager<ApplicationRole>>(), users, new KeyLocalizer());

        async Task<string> ToldAsync(string culture)
            => (await CodePagesRig.In(culture, () => page.UserRowsAsync(sara.Id))).Single(r => r.Node == "shop-orders").Override;
        Assert.Equal("Clerk: نمایش، Keeper: پنهان", await ToldAsync("fa"));
        Assert.Equal("Clerk: Show, Keeper: Hide", await ToldAsync("en"));
    }

    [Theory]
    [InlineData("/p/shop.order", "list")]
    [InlineData("/p/shop.order.detail", "list")]
    [InlineData("/f/shop.order/5", "list")]
    [InlineData("/shop/order/", "list")]
    [InlineData("/p/shop.order.board", "board")]
    [InlineData("/p/shop.orders", null)]
    [InlineData("/", null)]
    public void The_open_entry_is_found_by_its_page(string path, string? key)
    {
        NavigationMenuItemDto Link(string k, string at) => new() { Key = k, Kind = NavigationMenuItemKinds.Link, ExternalPath = at };
        var links = new[] { Link("list", "/shop/order"), Link("board", "/p/shop.order.board"), Link("home", "/p/home") };
        Assert.Equal(key ?? "", string.Join(' ', DynamicSidebarBuilder.ActiveLinkKeys(links, new SidebarRouteContext(null, "PageHost", "Index", path))));
    }
}
