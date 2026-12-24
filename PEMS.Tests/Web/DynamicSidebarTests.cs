using System.Reflection;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Web;

/// <summary>
/// The side menu as rows: the menu the shipped definitions make is well formed (keys, submenus, icons, badges, titles in both languages), the sync adds and never overwrites what an administrator
/// changed, the management service checks its input, the badges count only what an entry names. Who sees an entry: <see cref="MenuVisibilityTests"/> and MenuByRoleTests.
/// </summary>
public class DynamicSidebarTests
{
    private const string OpenCountBadge = NavigationBadges.SourcePrefix + "example-open-count";

    [Fact]
    public void Every_shipped_entry_has_its_own_key_a_submenu_that_exists_an_icon_a_known_badge_and_a_title_in_both_languages()
    {
        var all = ShippedMenu.All.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        Assert.True(all.Count > 300, "the shipped menu was read: " + all.Count);
        foreach (var d in all.Values)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.TitleEn) || string.IsNullOrWhiteSpace(d.TitleFa), d.Key + ": a title in fa and en");
            Assert.True(NavigationMenuService.IsValidIcon(d.Icon), d.Key + ": " + d.Icon);
            Assert.True(d.VisibilityRule.Length <= 400, d.Key + ": the condition fits its column");
            if (d.BadgeKey != null) Assert.True(NavigationBadges.Find(d.BadgeKey) is not null && d.BadgeKey.Length <= 60, d.Key + ": " + d.BadgeKey);
            Assert.Equal(d.Kind == NavigationMenuItemKinds.Link, d.ExternalPath != null);
            if (d.ParentKey == null) { Assert.NotEqual(NavigationMenuItemKinds.Subheading, d.Kind); continue; }
            Assert.True(all.TryGetValue(d.ParentKey, out var parent) && parent.Kind != NavigationMenuItemKinds.Link, d.Key + ": the submenu " + d.ParentKey);
            if (d.Kind != NavigationMenuItemKinds.Link) Assert.Equal((NavigationMenuItemKinds.Subheading, NavigationMenuItemKinds.Section), (d.Kind, parent!.Kind));
        }
    }

    [Fact]
    public void Every_badge_of_the_list_has_a_name_in_both_languages()
    {
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.fa.resx" })
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(dir!.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
            var keys = XDocument.Load(Path.Combine(dir.FullName, "PEMS.Web", "Resources", file)).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
            Assert.All(NavigationBadges.All, b => Assert.Contains(b.TitleKey, keys));
        }
    }

    private sealed record Env(PEMSDbContext Ctx, NavigationMenuService Menu);

    private static async Task<Env> EnvAsync(string name)
    {
        var ctx = PemsDbContextFactory.CreateInMemory("DynSidebar_" + name + Guid.NewGuid());
        var menu = new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions()));
        await menu.SyncDefaultsAsync(ShippedMenu.All);
        return new Env(ctx, menu);
    }

    [Fact]
    public async Task Sync_IsAdditive_UpdatesCodeOwnedFields_AndNeverOverwritesAdminChanges()
    {
        var env = await EnvAsync(nameof(Sync_IsAdditive_UpdatesCodeOwnedFields_AndNeverOverwritesAdminChanges));
        var row = env.Ctx.NavigationMenuItems.Single(x => x.Key == "eng.transmittal");
        row.TitleFa = "مدارک فروشنده"; row.Icon = "bi-star"; row.SortOrder = 5; row.IsActive = false; row.BadgeKey = OpenCountBadge;
        row.ModifiedDate = DateTime.Now;                            // what UpdateAsync and MoveAsync write: the administrator's mark
        await env.Ctx.SaveChangesAsync();

        var changedDefs = ShippedMenu.All.Select(d => d.Key == "eng.transmittal" ? d with { VisibilityRule = "Perm:VDR.View", Icon = "bi-x" } : d).ToList();
        var changed = await env.Menu.SyncDefaultsAsync(changedDefs);

        Assert.Equal(1, changed);
        row = env.Ctx.NavigationMenuItems.Single(x => x.Key == "eng.transmittal");
        Assert.Equal("Perm:VDR.View", row.VisibilityRule);          // مالکیت کد
        Assert.Equal("مدارک فروشنده", row.TitleFa);                // مالکیت مدیر
        Assert.Equal("bi-star", row.Icon);
        Assert.Equal(5, row.SortOrder);
        Assert.False(row.IsActive);
        Assert.Equal(OpenCountBadge, row.BadgeKey);
        Assert.Equal(0, await env.Menu.SyncDefaultsAsync(changedDefs));   // Idempotent
    }

    [Fact]
    public async Task SCRUM_767_a_row_no_administrator_changed_takes_the_shipped_place_icon_and_titles_and_a_changed_one_keeps_them()
    {
        NavigationMenuItemDefinition Link(string key, int order, string icon, string parent) =>
            ShippedMenu.All.First(d => d.ParentKey != null) with { Key = key, ParentKey = parent, SortOrder = order, Icon = icon, TitleEn = key + icon, TitleFa = key + icon };
        var ctx = PEMS.Tests.TestSupport.PemsDbContextFactory.CreateInMemory("MenuFollow_" + Guid.NewGuid());
        var menu = new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions()));
        await menu.SyncDefaultsAsync([Link("a", 1, "bi-1", "p"), Link("b", 2, "bi-1", "p"), Link("c", 1, "bi-1", "q"), Link("d", 2, "bi-1", "q")]);
        var off = ctx.NavigationMenuItems.Single(x => x.Key == "b"); off.IsActive = false;                           // switched off, whoever did it
        var kept = ctx.NavigationMenuItems.Single(x => x.Key == "d"); kept.TitleEn = "Mine"; kept.ModifiedDate = DateTime.Now;
        await ctx.SaveChangesAsync();

        NavigationMenuItemDefinition[] next = [Link("a", 2, "bi-2", "p"), Link("b", 1, "bi-2", "p"), Link("c", 9, "bi-2", "q"), Link("d", 1, "bi-2", "q")];
        Assert.Equal(3, await menu.SyncDefaultsAsync(next));
        var rows = ctx.NavigationMenuItems.ToDictionary(x => x.Key);
        Assert.Equal((2, "bi-2", "abi-2"), (rows["a"].SortOrder, rows["a"].Icon, rows["a"].TitleEn));
        Assert.Equal((1, false), (rows["b"].SortOrder, rows["b"].IsActive));                                         // moved, and still off
        Assert.Equal((1, "bi-2"), (rows["c"].SortOrder, rows["c"].Icon));                                            // the administrator arranged this parent: the order stays
        Assert.Equal((2, "bi-1", "Mine"), (rows["d"].SortOrder, rows["d"].Icon, rows["d"].TitleEn));
        Assert.Null(rows["a"].ModifiedDate);                                                                         // the sync leaves no administrator mark, so the next release works too
        Assert.Equal(0, await menu.SyncDefaultsAsync(next));
    }

    [Fact]
    public async Task Update_ValidatesParentKindIconAndConcurrencyAndInvalidatesTheCache()
    {
        var env = await EnvAsync(nameof(Update_ValidatesParentKindIconAndConcurrencyAndInvalidatesTheCache));
        Assert.Equal("Nav_Err_Parent", (await env.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "sec.eng", ParentKey = "sec.ai", IsActive = true })).Error);
        Assert.Equal("Nav_Err_Parent", (await env.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "cmms.sub.planning", ParentKey = null, IsActive = true })).Error);
        Assert.Equal("Nav_Err_Parent", (await env.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "eng.transmittal", ParentKey = "eng.mdb", IsActive = true })).Error);
        Assert.Equal("Nav_Err_Icon", (await env.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "eng.transmittal", ParentKey = "sec.eng", Icon = "bi-x\" onmouseover=\"x", IsActive = true })).Error);

        var before = await env.Menu.GetMenuAsync();
        Assert.Contains(before, i => i.Key == "eng.transmittal");
        Assert.True((await env.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "eng.transmittal", ParentKey = "sec.procurement", IsActive = true, Icon = "bi-journal-check" })).Success);
        var moved = (await env.Menu.GetMenuAsync()).Single(i => i.Key == "eng.transmittal");
        Assert.Equal("sec.procurement", moved.ParentKey);   // کش باطل شده است
    }

    [Fact]
    public async Task CustomLink_RequiresAnExistingRouteAndPermission_AndOnlyCustomLinksCanBeDeleted()
    {
        var env = await EnvAsync(nameof(CustomLink_RequiresAnExistingRouteAndPermission_AndOnlyCustomLinksCanBeDeleted));
        Func<string, Task<bool>> perms = p => Task.FromResult(p == "WorkOrder.View");
        Func<string?, string, string, bool> routes = (a, c, x) => a == null && c == "WorkOrder" && x == "Index";
        NavigationMenuCustomLinkInput Input(Action<NavigationMenuCustomLinkInput>? edit = null)
        {
            var i = new NavigationMenuCustomLinkInput { ParentKey = "sec.cmms", TitleEn = "My WOs", TitleFa = "دستورکارهای من", Controller = "WorkOrder", Action = "Index", RequiredPermission = "WorkOrder.View" };
            edit?.Invoke(i);
            return i;
        }

        Assert.Equal("Nav_Err_Route", (await env.Menu.AddCustomLinkAsync(Input(i => i.Controller = "Nope"), perms, routes)).Error);
        Assert.Equal("Nav_Err_Route", (await env.Menu.AddCustomLinkAsync(Input(i => i.Controller = "https://evil.example"), perms, routes)).Error);
        Assert.Equal("Nav_Err_Permission", (await env.Menu.AddCustomLinkAsync(Input(i => i.RequiredPermission = "Invented.View"), perms, routes)).Error);
        Assert.Equal("Nav_Err_Parent", (await env.Menu.AddCustomLinkAsync(Input(i => i.ParentKey = "eng.transmittal"), perms, routes)).Error);
        Assert.Equal("Nav_Err_TitleRequired", (await env.Menu.AddCustomLinkAsync(Input(i => i.TitleFa = " "), perms, routes)).Error);

        Assert.True((await env.Menu.AddCustomLinkAsync(Input(), perms, routes)).Success);
        var custom = env.Ctx.NavigationMenuItems.Single(x => !x.IsSystem);
        Assert.Equal("Perm:WorkOrder.View", custom.VisibilityRule);
        Assert.StartsWith(NavigationMenuService.CustomKeyPrefix, custom.Key);

        Assert.Equal("Nav_Err_SystemItem", (await env.Menu.DeleteCustomAsync("eng.transmittal")).Error);
        Assert.True((await env.Menu.DeleteCustomAsync(custom.Key)).Success);
        Assert.True(env.Ctx.NavigationMenuItems.Any(x => x.Key == "eng.transmittal"));
    }

    private class Stub<T> : DispatchProxy where T : class
    {
        public Dictionary<string, Func<object?[]?, object?>> On { get; } = new();
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            On.TryGetValue(m!.Name, out var h) ? h(args) : throw new InvalidOperationException("unexpected call " + m.Name);
        public static (T Proxy, Stub<T> Stub) New() { var p = Create<T, Stub<T>>(); return (p, (Stub<T>)(object)p); }
    }

    [Fact]
    public async Task Badges_count_the_own_work_and_the_sources_the_menu_names_and_ignore_every_other_key()
    {
        var (myWork, mw) = Stub<IMyWorkService>.New();
        mw.On["GetSummaryAsync"] = _ => Task.FromResult(new MyApprovalsSummaryDto { Total = 7, Overdue = 2, ByModule = new Dictionary<string, int> { ["Desk"] = 3 } });
        var (notifications, ns) = Stub<INotificationService>.New();
        ns.On["GetUnreadCountAsync"] = _ => Task.FromResult(4);
        var (menu, ms) = Stub<INavigationMenuService>.New();
        ms.On["GetMenuAsync"] = _ => Task.FromResult<IReadOnlyList<NavigationMenuItemDto>>(new[] { new NavigationMenuItemDto { Key = "example.item", BadgeKey = OpenCountBadge } });
        var svc = new NavigationBadgeService(myWork, notifications, new FakeReads(5), menu);
        var result = await svc.GetCountsAsync([NavigationBadges.MyWorkPending, NavigationBadges.MyWorkOverdue, "mywork.module.Desk", "mywork.module.Other", NavigationBadges.NotificationsUnread, OpenCountBadge,
            "sql:select 1", NavigationBadges.SourcePrefix + "not-in-the-menu"], userId: 1, employeeId: 10, roles: ["X"]);

        Assert.Equal(new Dictionary<string, int>
        {
            [NavigationBadges.MyWorkPending] = 7, [NavigationBadges.MyWorkOverdue] = 2, ["mywork.module.Desk"] = 3, ["mywork.module.Other"] = 0, [NavigationBadges.NotificationsUnread] = 4, [OpenCountBadge] = 5,
        }, result);
    }

    [Fact]
    public async Task Badges_WithoutALinkedEmployee_SkipMyWorkWithoutFailing()
    {
        var (myWork, _) = Stub<IMyWorkService>.New();        // هر فراخوانی = خطا؛ نباید صدا زده شود
        var (notifications, ns) = Stub<INotificationService>.New();
        ns.On["GetUnreadCountAsync"] = _ => Task.FromResult(1);
        var tasks = new FakeReads(0);
        var (menu, _) = Stub<INavigationMenuService>.New();
        var svc = new NavigationBadgeService(myWork, notifications, tasks, menu);

        var result = await svc.GetCountsAsync(new[] { NavigationBadges.MyWorkPending, NavigationBadges.NotificationsUnread }, 1, null, Array.Empty<string>());

        Assert.False(result.ContainsKey(NavigationBadges.MyWorkPending));
        Assert.Equal(1, result[NavigationBadges.NotificationsUnread]);
    }

    private sealed class FakeReads(int open) : PEMS.Web.Definitions.IDefinedReads
    {
        public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsAsync(string key, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<T>> RowsAsync<T>(string key, object? filters = null, int take = 200, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> CountAsync(string key, CancellationToken ct = default) => Task.FromResult(open);
        public Task<string?> RunAsync(string key, object values, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class Descriptors : IActionDescriptorCollectionProvider
    {
        public ActionDescriptorCollection ActionDescriptors { get; }
        public Descriptors(params ControllerActionDescriptor[] items) => ActionDescriptors = new ActionDescriptorCollection(items, 1);
    }

    private static ControllerActionDescriptor Action(string controller, string action, string? area = null, string? httpMethod = null)
    {
        var d = new ControllerActionDescriptor { ControllerName = controller, ActionName = action, RouteValues = new Dictionary<string, string?>() };
        if (area != null) d.RouteValues["area"] = area;
        d.EndpointMetadata = httpMethod == null ? new List<object>() : new List<object> { new HttpMethodMetadata(new[] { httpMethod }) };
        return d;
    }

    [Fact]
    public void AdminController_IsSystemAdminOnly()
    {
        // SCRUM-636: the menu editor is operations of the page service, every one for SystemAdmin only
        var operations = PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        foreach (var action in new[] { "Rows", "Save", "Move", "AddLink", "Delete", "ItemOf" })
            Assert.Contains(SystemRoles.SystemAdmin, operations.Get("NavigationMenu", action)!.Roles);
    }

    [Fact]
    public async Task AdminController_RouteCheck_AcceptsOnlyExistingGetActionsInTheRightArea()
    {
        var env = await EnvAsync(nameof(AdminController_RouteCheck_AcceptsOnlyExistingGetActionsInTheRightArea));
        var c = new PEMS.Web.Services.NavigationMenuPageService(env.Menu,
            new Descriptors(Action("WorkOrder", "Index"), Action("WorkOrder", "Delete", httpMethod: "POST"), Action("MaterialItem", "Index", "Warehouse")),
            new PassThroughLocalizer(), new ServiceCollection().BuildServiceProvider());

        Assert.True(c.RouteExists(null, "WorkOrder", "Index"));
        Assert.False(c.RouteExists(null, "WorkOrder", "Delete"));
        Assert.False(c.RouteExists(null, "MaterialItem", "Index"));
        Assert.True(c.RouteExists("Warehouse", "MaterialItem", "Index"));
        Assert.False(c.RouteExists(null, "Nope", "Index"));
    }

    private sealed class PassThroughLocalizer : Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>
    {
        public Microsoft.Extensions.Localization.LocalizedString this[string name] => new(name, name);
        public Microsoft.Extensions.Localization.LocalizedString this[string name, params object[] arguments] => new(name, name);
        public IEnumerable<Microsoft.Extensions.Localization.LocalizedString> GetAllStrings(bool includeParentCultures) => Array.Empty<Microsoft.Extensions.Localization.LocalizedString>();
    }
}
