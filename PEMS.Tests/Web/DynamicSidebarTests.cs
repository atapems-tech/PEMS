using System.Reflection;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Navigation;
using PEMS.Web.Security;

namespace PEMS.Tests.Web;

/// <summary>
/// سایدبار داده‌محور (تصمیم‌های مالک: Migration، فقط SystemAdmin، آیتم بدون سیگنال مجوز نمایان، شمارنده‌های شخصی و ماژولی).
///  1) parity with the former sidebar (target, icon, title key, order, rule), pinned in Snapshots/sidebar-menu.txt (B12, SCRUM-1142);
///  2) سلامت کاتالوگ (کلید یکتا، والد معتبر، قاعده‌ی معتبر، مسیر موجود، کلید بومی‌سازی در هر دو زبان)؛
///  3) رفتار نمایش برای نقش‌های نماینده، آیتم فعال، Override مدیر، سرکوب زیرتیتر خالی؛
///  4) سرویس مدیریت (همگام‌سازی افزایشی، اعتبارسنجی، کش)، شمارنده‌ها و کنترلر مدیریت.
/// </summary>
public class DynamicSidebarTests
{
    private const string OpenCountBadge = NavigationBadges.SourcePrefix + "example-open-count";

    // ==============================================================================
    // 1) هم‌ارزی ساختاری با سایدبار قدیمی
    // ==============================================================================

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    /// <summary>
    /// SCRUM-1070: the default menu with the links that moved to the menu of their module (<c>MenuSection</c> of the shipped container) and stayed in the place they had: the same parent and order.
    /// The module's own section is not one of them.
    /// </summary>
    private static readonly IReadOnlyList<NavigationMenuItemDefinition> Shown =
    [
        .. NavigationMenuDefaults.All,
        .. MenuDefinitions.From(ShippedDefinitions.All("menu").Where(d => d.Held && (d.Key == MenuSection.KeyOf("part-catalogue") || d.Key == MenuSection.KeyOf("ai")))
            .Select(d => new PublishedDefinition("menu", d.Key, d.AppKey, 1, d.PayloadJson, "h"))).Where(i => i.ParentKey is not null),
    ];

    /// <summary>B12 (SCRUM-1142): the former sidebar view is gone; the parity it proved (every link with the same target, icon, title key and
    /// order, plus the visibility rule) is pinned in Snapshots/sidebar-menu.txt, one line per item in the order the sidebar shows them.</summary>
    private static List<string> CatalogLines()
    {
        var all = Shown;
        var lines = new List<string>();
        void Walk(string? parent, int depth)
        {
            foreach (var d in all.Where(x => x.ParentKey == parent).OrderBy(x => x.SortOrder))
            {
                lines.Add(string.Join(" | ", new string(' ', depth * 2) + d.Key, d.Kind.ToLowerInvariant(), d.ExternalPath ?? "", d.Icon ?? "", d.TitleKey, d.VisibilityRule));
                if (d.Kind != NavigationMenuItemKinds.Link) Walk(d.Key, depth + 1);
            }
        }
        Walk(null, 0);
        return lines;
    }

    [Fact]
    public void Catalog_KeepsEveryLinkOfTheFormerSidebar_WithTheSameTargetIconTitleRuleAndOrder()
    {
        var pinned = File.ReadAllLines(Path.Combine(Root(), "PEMS.Tests", "Web", "Snapshots", "sidebar-menu.txt")).Where(l => l.Length > 0).ToList();
        Assert.Equal(122, pinned.Count);   // 122 of the former sidebar and the four of the vendor list (SCRUM-1197), less the two task items the tasks module menu owns and the VDR and Help administration items the vdr and help module menus own
        Assert.Equal(pinned, CatalogLines());
    }

    // ==============================================================================
    // 2) سلامت کاتالوگ
    // ==============================================================================

    [Fact]
    public void Catalog_KeysAreUnique_ParentsExistAndAreContainers_RulesAndIconsAndBadgesAreValid()
    {
        var all = NavigationMenuDefaults.All;
        Assert.Equal(all.Count, all.Select(d => d.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var d in all)
        {
            Assert.Empty(NavigationRuleEvaluator.Validate(d.VisibilityRule));
            Assert.True(NavigationMenuService.IsValidIcon(d.Icon), d.Key + ": " + d.Icon);
            if (d.BadgeKey != null) Assert.NotNull(NavigationBadges.Find(d.BadgeKey));
            if (d.ParentKey == null) { Assert.NotEqual(NavigationMenuItemKinds.Subheading, d.Kind); continue; }
            var parent = all.Single(p => p.Key == d.ParentKey);
            Assert.NotEqual(NavigationMenuItemKinds.Link, parent.Kind);
            if (d.Kind == NavigationMenuItemKinds.Subheading) Assert.Equal(NavigationMenuItemKinds.Section, parent.Kind);
            Assert.NotEqual(NavigationMenuItemKinds.Section, d.Kind);
        }
    }

    [Fact]
    public void Catalog_EveryLinkTargetsAnExistingGetAction()
    {
        var controllers = typeof(PEMS.Web.Controllers.HomeController).Assembly.GetTypes()
            .Where(t => typeof(Controller).IsAssignableFrom(t) && !t.IsAbstract).ToList();
        foreach (var d in NavigationMenuDefaults.All.Where(x => x.Kind == NavigationMenuItemKinds.Link && x.ExternalPath == null))
        {
            var type = controllers.SingleOrDefault(t => t.Name == d.Controller + "Controller"
                && string.Equals(t.GetCustomAttribute<AreaAttribute>()?.RouteValue ?? "", d.Area ?? "", StringComparison.OrdinalIgnoreCase));
            Assert.True(type != null, $"{d.Key}: controller {d.Area}/{d.Controller} not found");
            var action = type!.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == d.Action).ToList();
            Assert.True(action.Any(m => m.GetCustomAttribute<HttpPostAttribute>() == null), $"{d.Key}: GET action {d.Action} not found");
        }
    }

    [Fact]
    public void Catalog_EveryTitleAndBadgeKey_ExistsInBothLanguages()
    {
        HashSet<string> Keys(string file) => XDocument.Load(Path.Combine(Root(), "PEMS.Web", "Resources", file))
            .Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        var en = Keys("SharedResource.resx");
        var fa = Keys("SharedResource.fa.resx");
        var needed = NavigationMenuDefaults.All.Select(d => d.TitleKey).Concat(NavigationBadges.All.Select(b => b.TitleKey)).Distinct();
        foreach (var k in needed)
        {
            Assert.True(fa.Contains(k), "missing fa: " + k);
            Assert.True(en.Contains(k) || !Regex.IsMatch(k, "^[A-Z][a-z]+_"), "missing en: " + k);   // کلیدهای جمله‌ای انگلیسی همان متن خود را نمایش می‌دهند
        }
    }

    // ==============================================================================
    // 3) رفتار نمایش
    // ==============================================================================

    private sealed class Env
    {
        public PEMSDbContext Ctx = null!;
        public NavigationMenuService Menu = null!;
        public DynamicSidebarBuilder Builder = null!;
        public PermissionService Permissions = null!;
        public AccessControlService Access = null!;
    }

    /// <summary>
    /// The seeded database (roles, permission defaults, access-control grants) is built once per test run and copied into a fresh in-memory database for every test:
    /// the access-control seed walks every role-permission row one grant at a time (about 14 s), so seeding per test took 13 s each (measured 2026-11-06, 475 of the 576 s of the Web family).
    /// </summary>
    private static readonly Lazy<Task<(PEMSDbContext Ctx, List<(Type Type, PropertyValues Values)> Rows)>> Baseline = new(async () =>
    {
        var ctx = PemsDbContextFactory.CreateInMemory("DynSidebar_baseline");
        foreach (var roleName in SystemRoles.All.Concat(new[] { "Test.Contracts", "Test.DiscMaster", "Test.Requester" }))
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();
        var access = new AccessControlService(ctx);
        await new PermissionService(ctx, access).SeedDefaultsAsync();
        await new RoleModuleActionService(ctx, access).SeedDefaultsAsync();
        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());
        await new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions())).SyncDefaultsAsync(Shown);   // SCRUM-393: the default menu is part of the copied baseline, a test's own sync then finds nothing to add

        // read every table with tracking so the property values (shadow keys included) can be copied
        ctx.ChangeTracker.Clear();
        var set = typeof(DbContext).GetMethods().First(m => m.Name == nameof(DbContext.Set) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
        foreach (var entityType in ctx.Model.GetEntityTypes().Where(t => !t.IsOwned() && !t.HasSharedClrType && t.FindPrimaryKey() != null))
        {
            var query = (IQueryable)set.MakeGenericMethod(entityType.ClrType).Invoke(ctx, null)!;
            foreach (var _ in query) { }
        }
        var rows = ctx.ChangeTracker.Entries().Select(e => (e.Metadata.ClrType, e.CurrentValues.Clone())).ToList();
        return (ctx, rows);
    });

    private static async Task<Env> EnvAsync(string name)
    {
        var (_, rows) = await Baseline.Value;
        var ctx = PemsDbContextFactory.CreateInMemory("DynSidebar_" + name);
        foreach (var (type, values) in rows)
        {
            var copy = Activator.CreateInstance(type)!;
            var entry = ctx.Entry(copy);
            entry.CurrentValues.SetValues(values);
            entry.State = EntityState.Added;
        }
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();
        var access = new AccessControlService(ctx);
        var permissions = new PermissionService(ctx, access);
        var menu = new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions()));
        await menu.SyncDefaultsAsync(Shown);
        var builder = new DynamicSidebarBuilder(menu, new NavigationVisibilityResolver(new NavigationVisibilityOverrideService(ctx), access),
            permissions, new RoleModuleActionService(ctx, access));
        return new Env { Ctx = ctx, Menu = menu, Builder = builder, Permissions = permissions, Access = access };
    }

    private static async Task GrantAsync(Env env, string role, string module, Action<RolePermission> flags)
    {
        var row = new RolePermission { RoleName = role, ModuleName = module, CanView = false, CreatedDate = DateTime.Now };
        flags(row);
        env.Ctx.RolePermissions.Add(row);
        await env.Ctx.SaveChangesAsync();
        await AccessControlSeeder.SyncModuleFromRolePermissionAsync(env.Ctx, role, module);   // the one row, not the whole table again
    }

    private static async Task<List<SidebarNode>> BuildAsync(Env env, string[] roles, string controller = "Home", string action = "Index", string? area = null)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)), "test"));
        return await env.Builder.BuildAsync(principal, roles, new SidebarRouteContext(area, controller, action),
            i => i.ExternalPath ?? $"/{i.Area}/{i.Controller}/{i.Action}", k => k);
    }

    private static List<SidebarNode> Flat(List<SidebarNode> roots) => roots.SelectMany(r => new[] { r }.Concat(r.Descendants())).ToList();
    private static HashSet<string> Keys(List<SidebarNode> roots) => Flat(roots).Select(n => n.Key).ToHashSet();

    [Fact]
    public async Task AnInactiveSection_HidesItsChildren_EvenWhenTheChildRowsAreActive()
    {
        // B12 (SCRUM-1142): a module menu shipped "hidden" inserts only its root switched off; the sidebar never reaches the children
        var env = await EnvAsync(nameof(AnInactiveSection_HidesItsChildren_EvenWhenTheChildRowsAreActive));
        await env.Menu.SyncDefaultsAsync(new List<NavigationMenuItemDefinition>
        {
            new("hidden.mod", null, NavigationMenuItemKinds.Section, 5000, "Hidden module", "bi-box", "Always", HiddenByDefault: true),
            new("hidden.mod.list", "hidden.mod", NavigationMenuItemKinds.Link, 1, "Hidden list", "bi-list", "Always", ExternalPath: "/p/hidden-list"),
        });
        Assert.True(env.Ctx.NavigationMenuItems.Single(i => i.Key == "hidden.mod.list").IsActive);
        Assert.False(env.Ctx.NavigationMenuItems.Single(i => i.Key == "hidden.mod").IsActive);

        var keys = Keys(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }));
        Assert.Contains("home", keys);
        Assert.DoesNotContain("hidden.mod", keys);
        Assert.DoesNotContain("hidden.mod.list", keys);
    }

    [Fact]
    public async Task UserWithoutRoles_SeesOnlyDashboardAndMyWork()
    {
        var env = await EnvAsync(nameof(UserWithoutRoles_SeesOnlyDashboardAndMyWork));
        var keys = Keys(await BuildAsync(env, Array.Empty<string>()));
        Assert.Equal(new[] { "home", "mywork" }.ToHashSet(), keys);
    }

    [Fact]
    public async Task SystemAdmin_SeesEveryBuiltInLink()
    {
        var env = await EnvAsync(nameof(SystemAdmin_SeesEveryBuiltInLink));
        var keys = Keys(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }));
        var expected = NavigationMenuDefaults.All.Where(d => d.Kind == NavigationMenuItemKinds.Link).Select(d => d.Key);
        Assert.Empty(expected.Except(keys));
    }

    [Fact]
    public async Task PerItemPermission_HidesLinksTheUserCannotOpen_InsideAVisibleSection()
    {
        var env = await EnvAsync(nameof(PerItemPermission_HidesLinksTheUserCannotOpen_InsideAVisibleSection));
        var roleId = env.Ctx.Roles.Single(r => r.Name == "Test.Contracts").Id;
        env.Ctx.NavigationVisibilityOverrides.Add(new NavigationVisibilityOverride { RoleId = roleId, ModuleKey = "ContractManagement", IsVisible = true });
        await env.Ctx.SaveChangesAsync();
        await GrantAsync(env, "Test.Contracts", "Contracts", r => r.CanView = true);

        var keys = Keys(await BuildAsync(env, new[] { "Test.Contracts" }));

        Assert.Contains("sec.procurement", keys);
        Assert.Contains("proc.sub.contracts", keys);
        Assert.Contains("proc.contracts", keys);
        Assert.DoesNotContain("proc.vendors", keys);    // بدون Vendors.View
        Assert.DoesNotContain("proc.po", keys);         // بدون PurchaseOrder.View
        Assert.Contains("proc.milestones", keys);       // بدون سیگنال مجوز: مثل امروز نمایان
        // SCRUM-423: پیوندهای خریدِ مهندسی و انبار در همان بخش، بدون ماژول خودشان دیده نمی‌شوند
        Assert.DoesNotContain("proc.sub.purchasing", keys);
        Assert.DoesNotContain("proc.mr", keys);
        Assert.DoesNotContain("proc.sub.warehouse", keys);
    }

    /// <summary>
    /// SCRUM-423: پیوندهای منتقل‌شده به «تدارکات و زنجیره‌ی تأمین» همان دروازه‌ی قبلی را دارند به‌اضافه‌ی ماژول بخش قبلی‌شان،
    /// پس هیچ نقشی پیوندی بیشتر یا کمتر از قبل نمی‌بیند؛ و هیچ کنترلر تدارکاتی دیگر بخش مهندسی را باز نمی‌کند.
    /// </summary>
    [Theory]
    [InlineData("proc.mr", "Module:EngineeringManagement&Perm:MaterialRequisition.View")]
    [InlineData("proc.package", "Module:EngineeringManagement&Perm:ProcurementPackage.View")]
    [InlineData("proc.tender", "Module:EngineeringManagement&Perm:Tender.View")]
    [InlineData("proc.po", "Module:ContractManagement&Perm:PurchaseOrder.View")]
    [InlineData("proc.vendors", "Module:ContractManagement&Perm:Vendors.View")]
    [InlineData("proc.contracts", "Module:ContractManagement&Perm:Contracts.View")]
    [InlineData("proc.milestones", "Module:ContractManagement")]
    [InlineData("proc.claims", "Module:ContractManagement")]
    [InlineData("proc.wh.irn", "Module:Inventory&Perm:IRN.View")]
    [InlineData("proc.wh.partcatalogue", "RoleAction:PartCatalogue.Create|RoleAction:PartCatalogue.Review|RoleAction:PartCatalogue.Approve|RoleAction:PartCatalogue.Admin")]
    [InlineData("proc.wh.partcatalogue.reports", "RoleAction:PartCatalogue.View|RoleAction:PartCatalogue.Review|RoleAction:PartCatalogue.Approve|RoleAction:PartCatalogue.Admin")]   // SCRUM-478
    public void ProcurementSection_KeepsEveryLinksFormerGate(string key, string rule)
    {
        var all = Shown;
        Assert.Equal(rule, all.Single(d => d.Key == key).VisibilityRule);
        var section = all.Single(d => d.Key == "sec.procurement");
        // SCRUM-478: a user with only PartCatalogue View sees the section for the Part Catalogue reports
        Assert.Equal("Module:EngineeringManagement|Module:ContractManagement|Module:Inventory|RoleAction:PartCatalogue.View|RoleAction:PartCatalogue.Create|RoleAction:PartCatalogue.Review|RoleAction:PartCatalogue.Approve|RoleAction:PartCatalogue.Admin", section.VisibilityRule);
        string? parent = all.Single(d => d.Key == key).ParentKey;
        while (parent != null && parent != "sec.procurement") parent = all.Single(d => d.Key == parent).ParentKey;
        Assert.Equal("sec.procurement", parent);

        foreach (var c in new[] { "ProcurementPackage", "Tender", "MaterialRequisition" })
            Assert.DoesNotContain(c, all.Single(d => d.Key == "sec.eng").ExtraActiveControllers!.Split(','));
        Assert.DoesNotContain(all, d => d.Key is "sec.contract" or "sec.inventory");
        Assert.Contains("sec.contract", NavigationMenuDefaults.RetiredKeys);
        Assert.Contains("wh.material", NavigationMenuDefaults.RetiredKeys);
    }

    [Fact]
    public void Sidebar_HasOneProcurementSection_AndTheEngineeringSectionNoLongerLinksPurchasing()
    {
        // B12 (SCRUM-1142): checked on the menu definition (the former sidebar view is gone)
        var all = NavigationMenuDefaults.All;
        List<NavigationMenuItemDefinition> Under(string key) => all.Where(d => d.ParentKey == key).SelectMany(d => new[] { d }.Concat(Under(d.Key))).ToList();
        Assert.Single(all, d => d.Key == "sec.procurement" && d.ParentKey == null);
        Assert.DoesNotContain(all, d => d.Key is "sec.contract" or "sec.inventory");
        var eng = Under("sec.eng");
        foreach (var c in new[] { "ProcurementPackage", "Tender", "MaterialRequisition" })
            Assert.DoesNotContain(eng, d => d.Controller == c);
        Assert.DoesNotContain(eng, d => d.ExternalPath == "/p/tenders");
        Assert.Contains(Under("sec.procurement"), d => d.ExternalPath == "/p/tenders");   // the tender list is a definition page (SCRUM-759)
    }

    [Fact]
    public async Task Sync_RetiresTheOldProcurementContractAndWarehouseRows_AndAddsTheNewSection()
    {
        var env = await EnvAsync(nameof(Sync_RetiresTheOldProcurementContractAndWarehouseRows_AndAddsTheNewSection));
        foreach (var key in new[] { "sec.contract", "contract.vendors", "eng.tender", "sec.inventory", "wh.material" })
            env.Ctx.NavigationMenuItems.Add(new NavigationMenuItem { Key = key, Kind = NavigationMenuItemKinds.Link, TitleKey = key, VisibilityRule = "Always", IsActive = true, IsSystem = true, CreatedDate = DateTime.Now });
        await env.Ctx.SaveChangesAsync();

        await env.Menu.SyncDefaultsAsync(NavigationMenuDefaults.All, default, NavigationMenuDefaults.RetiredKeys);

        Assert.All(env.Ctx.NavigationMenuItems.Where(x => x.Key == "sec.contract" || x.Key == "contract.vendors" || x.Key == "eng.tender" || x.Key == "sec.inventory" || x.Key == "wh.material").ToList(),
            r => Assert.False(r.IsActive, r.Key));
        var keys = Keys(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }));
        Assert.Contains("proc.tender", keys);
        Assert.Contains("proc.wh.material", keys);
        Assert.DoesNotContain("eng.tender", keys);
        Assert.DoesNotContain("sec.contract", keys);
    }

    [Fact]
    public async Task AdminModuleOverride_HidesTheWholeSection()
    {
        var env = await EnvAsync(nameof(AdminModuleOverride_HidesTheWholeSection));
        var roleId = env.Ctx.Roles.Single(r => r.Name == SystemRoles.SystemAdmin).Id;
        env.Ctx.NavigationVisibilityOverrides.Add(new NavigationVisibilityOverride { RoleId = roleId, ModuleKey = "QualityControl", IsVisible = false });
        await env.Ctx.SaveChangesAsync();

        var keys = Keys(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }));

        Assert.DoesNotContain("sec.quality", keys);
        Assert.DoesNotContain("quality.qc", keys);
    }

    [Fact]
    public async Task DisciplineMasterOnly_SeesAdministrationWithOnlyTheDisciplineLink()
    {
        var env = await EnvAsync(nameof(DisciplineMasterOnly_SeesAdministrationWithOnlyTheDisciplineLink));
        await GrantAsync(env, "Test.DiscMaster", "DisciplineMaster", r => r.CanView = true);

        var roots = await BuildAsync(env, new[] { "Test.DiscMaster" });
        var admin = Assert.Single(roots, n => n.Key == "sec.admin");

        Assert.Equal(new[] { "admin.sub.org", "admin.disciplines" }, admin.Descendants().Select(d => d.Key));
    }

    [Fact]
    public async Task PartCatalogueRequester_SeesWarehouseWithOnlyThePartCatalogueLink()
    {
        var env = await EnvAsync(nameof(PartCatalogueRequester_SeesWarehouseWithOnlyThePartCatalogueLink));
        env.Ctx.RoleModuleActions.Add(new RoleModuleAction { RoleName = "Test.Requester", Module = "PartCatalogue", Action = "Create" });
        await env.Ctx.SaveChangesAsync();
        var services = new ServiceCollection(); services.AddSingleton(env.Ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());

        var roots = await BuildAsync(env, new[] { "Test.Requester" });
        var proc = Assert.Single(roots, n => n.Key == "sec.procurement");

        Assert.Equal(new[] { "proc.sub.warehouse", "proc.wh.partcatalogue" }, proc.Descendants().Select(d => d.Key));
    }

    [Fact]
    public async Task HiddenItems_AreNotRendered_AndAnEmptySubheadingDisappears()
    {
        var env = await EnvAsync(nameof(HiddenItems_AreNotRendered_AndAnEmptySubheadingDisappears));
        foreach (var key in new[] { "cmms.strategy", "cmms.plan", "cmms.backlog", "cmms.calendar" })
            Assert.True((await env.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = key, ParentKey = "cmms.sub.planning", IsActive = false, Icon = "bi-gear" })).Success);

        var keys = Keys(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }));

        Assert.DoesNotContain("cmms.sub.planning", keys);
        Assert.DoesNotContain("cmms.plan", keys);
        Assert.Contains("cmms.workorder", keys);
    }

    [Fact]
    public async Task Reordering_IsReflectedInTheRenderedOrder()
    {
        var env = await EnvAsync(nameof(Reordering_IsReflectedInTheRenderedOrder));
        Assert.True((await env.Menu.MoveAsync("eng.projects", up: true)).Success);

        var eng = Assert.Single(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }), n => n.Key == "sec.eng");

        Assert.Equal(new[] { "eng.projects", "eng.dashboard" }, eng.Children.Take(2).Select(c => c.Key));
    }

    [Theory]
    [InlineData("Tender", "Details", null, "proc.tender", "proc.package")]
    public async Task ActiveLink_FollowsControllerActionAndDefaultRules(string controller, string action, string? area, string active, string inactive)
    {
        var env = await EnvAsync($"active_{controller}_{action}");
        var flat = Flat(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }, controller, action, area));

        Assert.True(flat.Single(n => n.Key == active).IsActive, active);
        Assert.False(flat.Single(n => n.Key == inactive).IsActive, inactive);
    }

    [Fact]
    public async Task Section_OpensForAPageWithoutItsOwnLink_AndForAnyAdminAreaPage()
    {
        var env = await EnvAsync(nameof(Section_OpensForAPageWithoutItsOwnLink_AndForAnyAdminAreaPage));
        var cmms = Flat(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }, "FailureModeCatalog", "Index"));
        Assert.True(cmms.Single(n => n.Key == "sec.cmms").IsActive);
        Assert.False(cmms.Single(n => n.Key == "sec.eng").IsActive);

        var admin = Flat(await BuildAsync(env, new[] { SystemRoles.SystemAdmin }, "SomeAdminPage", "Index", "Admin"));
        Assert.True(admin.Single(n => n.Key == "sec.admin").IsActive);
    }



    [Fact]
    public async Task AdminTitleOverride_IsUsedForTheCurrentLanguage()
    {
        var env = await EnvAsync(nameof(AdminTitleOverride_IsUsedForTheCurrentLanguage));
        var prev = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            Assert.True((await env.Menu.UpdateAsync(new NavigationMenuItemEditInput { Key = "mywork", TitleEn = "My Inbox", TitleFa = "کارتابل من", IsActive = true, Icon = "bi-inbox" })).Success);
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("fa-IR");
            var fa = Flat(await BuildAsync(env, Array.Empty<string>())).Single(n => n.Key == "mywork");
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en-US");
            var en = Flat(await BuildAsync(env, Array.Empty<string>())).Single(n => n.Key == "mywork");

            Assert.Equal("کارتابل من", fa.Title);
            Assert.Equal("My Inbox", en.Title);
            Assert.Equal("bi-inbox", en.Icon);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = prev; }
    }

    [Theory]
    [InlineData("Always", true)]
    [InlineData("Flag:Nope", false)]
    [InlineData("Bogus:Thing", false)]
    [InlineData("Perm:NoSuchResource.View", false)]
    [InlineData("Flag:On|Flag:Nope", true)]
    [InlineData("Flag:On&Flag:Nope", false)]
    [InlineData("Role:Tester&Flag:On", true)]
    [InlineData("", false)]
    public async Task RuleEvaluator_OrAndAndUnknownAtomsFailClosed(string rule, bool expected)
    {
        var env = await EnvAsync("rule_" + Math.Abs(rule.GetHashCode()));
        var evaluator = new NavigationRuleEvaluator(new NavigationVisibilitySnapshot(new HashSet<string>(), new HashSet<string>()),
            new Dictionary<string, bool> { ["On"] = true }, new[] { "Tester" }, env.Permissions, new RoleModuleActionService(env.Ctx, env.Access));

        Assert.Equal(expected, await evaluator.EvaluateAsync(rule));
    }

    // ==============================================================================
    // 4) سرویس مدیریت
    // ==============================================================================

    [Fact]
    public async Task Sync_IsAdditive_UpdatesCodeOwnedFields_AndNeverOverwritesAdminChanges()
    {
        var env = await EnvAsync(nameof(Sync_IsAdditive_UpdatesCodeOwnedFields_AndNeverOverwritesAdminChanges));
        var row = env.Ctx.NavigationMenuItems.Single(x => x.Key == "eng.transmittal");
        row.TitleFa = "مدارک فروشنده"; row.Icon = "bi-star"; row.SortOrder = 5; row.IsActive = false; row.BadgeKey = OpenCountBadge;
        row.ModifiedDate = DateTime.Now;                            // what UpdateAsync and MoveAsync write: the administrator's mark
        await env.Ctx.SaveChangesAsync();

        var changedDefs = NavigationMenuDefaults.All.Select(d => d.Key == "eng.transmittal" ? d with { VisibilityRule = "Perm:VDR.View", Icon = "bi-x" } : d).ToList();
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
            NavigationMenuDefaults.All.First(d => d.ParentKey != null) with { Key = key, ParentKey = parent, SortOrder = order, Icon = icon, TitleEn = key + icon, TitleFa = key + icon };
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

    // ==============================================================================
    // شمارنده‌ها
    // ==============================================================================

    private class Stub<T> : DispatchProxy where T : class
    {
        public Dictionary<string, Func<object?[]?, object?>> On { get; } = new();
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            On.TryGetValue(m!.Name, out var h) ? h(args) : throw new InvalidOperationException("unexpected call " + m.Name);
        public static (T Proxy, Stub<T> Stub) New() { var p = Create<T, Stub<T>>(); return (p, (Stub<T>)(object)p); }
    }

    [Fact]
    public async Task Badges_PersonalCountsAlways_ModuleCountsOnlyWithPermission_UnknownKeysIgnored()
    {
        var (myWork, mw) = Stub<IMyWorkService>.New();
        mw.On["GetSummaryAsync"] = _ => Task.FromResult(new MyApprovalsSummaryDto { Total = 7, Overdue = 2, ByModule = new Dictionary<string, int> { ["PartCatalogue"] = 3 } });
        var (notifications, ns) = Stub<INotificationService>.New();
        ns.On["GetUnreadCountAsync"] = _ => Task.FromResult(4);
        var tasks = new FakeReads(5);
        var (counts, cs) = Stub<INavigationCountService>.New();
        cs.On["CountOpenWorkOrdersAsync"] = _ => Task.FromResult(11);
        cs.On["CountStoreRequisitionsAwaitingApprovalAsync"] = _ => Task.FromResult(9);
        var permissions = new FakePermissionService();
        permissions.Denied.Add(("StoreRequisition", "Approve"));

        var (menu, ms) = Stub<INavigationMenuService>.New();
        ms.On["GetMenuAsync"] = _ => Task.FromResult<IReadOnlyList<NavigationMenuItemDto>>(new[] { new NavigationMenuItemDto { Key = "example.item", BadgeKey = OpenCountBadge } });
        var svc = new NavigationBadgeService(myWork, notifications, tasks, counts, permissions, menu);
        var result = await svc.GetCountsAsync(new[]
        {
            NavigationBadges.MyWorkPending, NavigationBadges.MyWorkOverdue, NavigationBadges.MyWorkPartCatalogue, NavigationBadges.MyWorkContract,
            NavigationBadges.NotificationsUnread, OpenCountBadge, NavigationBadges.WorkOrdersOpen,
            NavigationBadges.StoreRequisitionsAwaitingApproval, "sql:select 1", NavigationBadges.SourcePrefix + "not-in-the-menu"
        }, userId: 1, employeeId: 10, roles: new[] { "X" });

        Assert.Equal(7, result[NavigationBadges.MyWorkPending]);
        Assert.Equal(2, result[NavigationBadges.MyWorkOverdue]);
        Assert.Equal(3, result[NavigationBadges.MyWorkPartCatalogue]);
        Assert.Equal(0, result[NavigationBadges.MyWorkContract]);
        Assert.Equal(4, result[NavigationBadges.NotificationsUnread]);
        Assert.Equal(5, result[OpenCountBadge]);
        Assert.Equal(11, result[NavigationBadges.WorkOrdersOpen]);
        Assert.False(result.ContainsKey(NavigationBadges.StoreRequisitionsAwaitingApproval));   // بدون مجوز: محاسبه هم نمی‌شود
        Assert.False(result.ContainsKey("sql:select 1"));
        Assert.False(result.ContainsKey(NavigationBadges.SourcePrefix + "not-in-the-menu"));   // a source no menu item declares is never counted
    }

    [Fact]
    public async Task Badges_WithoutALinkedEmployee_SkipMyWorkWithoutFailing()
    {
        var (myWork, _) = Stub<IMyWorkService>.New();        // هر فراخوانی = خطا؛ نباید صدا زده شود
        var (notifications, ns) = Stub<INotificationService>.New();
        ns.On["GetUnreadCountAsync"] = _ => Task.FromResult(1);
        var tasks = new FakeReads(0);
        var (counts, _) = Stub<INavigationCountService>.New();
        var (menu, _) = Stub<INavigationMenuService>.New();
        var svc = new NavigationBadgeService(myWork, notifications, tasks, counts, new FakePermissionService(), menu);

        var result = await svc.GetCountsAsync(new[] { NavigationBadges.MyWorkPending, NavigationBadges.NotificationsUnread }, 1, null, Array.Empty<string>());

        Assert.False(result.ContainsKey(NavigationBadges.MyWorkPending));
        Assert.Equal(1, result[NavigationBadges.NotificationsUnread]);
    }

    // ==============================================================================
    // کنترلر مدیریت
    // ==============================================================================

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
            new PassThroughLocalizer());

        Assert.True(c.RouteExists(null, "WorkOrder", "Index"));
        Assert.False(c.RouteExists(null, "WorkOrder", "Delete"));
        Assert.False(c.RouteExists(null, "MaterialItem", "Index"));
        Assert.True(c.RouteExists("Warehouse", "MaterialItem", "Index"));
        Assert.False(c.RouteExists(null, "Nope", "Index"));
    }

    [Theory]
    [InlineData("Always", false)]
    [InlineData("Module:EngineeringManagement", false)]
    [InlineData("Module:Inventory&Perm:IRN.View", true)]
    [InlineData("CmmsItem:WorkOrder", true)]
    [InlineData("Flag:Replenishment", true)]
    public void NoPermissionSignal_MeansOnlySectionGateOrAlways(string rule, bool hasSignal)
        => Assert.Equal(hasSignal, PEMS.Web.Services.NavigationMenuPageService.HasPermissionSignal(rule));

    private sealed class PassThroughLocalizer : Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>
    {
        public Microsoft.Extensions.Localization.LocalizedString this[string name] => new(name, name);
        public Microsoft.Extensions.Localization.LocalizedString this[string name, params object[] arguments] => new(name, name);
        public IEnumerable<Microsoft.Extensions.Localization.LocalizedString> GetAllStrings(bool includeParentCultures) => Array.Empty<Microsoft.Extensions.Localization.LocalizedString>();
    }
}
