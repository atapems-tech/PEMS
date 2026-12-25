using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Navigation;
using PEMS.Web.Resources;

namespace PEMS.Tests.Search;

/// <summary>
/// SCRUM-64: the command palette and the /GlobalSearch page never show a record, menu or action the user cannot open.
/// (1) the texts of the palette; (2) a registered provider whose rule the user fails is not run, and results without a local link are dropped; (3) the types the models declare
/// (their rows, rights and row scope: TypedSearchShippedTests); (4) palette actions are data and follow the permission they name.
/// </summary>
public class CommandPaletteAccessTests
{
    // ---------------------------------------------------------------- (1) the texts of the page

    [Fact]
    public void Layout_LoadsThePaletteFromPemsUi_WithTextsFromResources()
    {
        var layout = File.ReadAllText(RepoFile("PEMS.Web", "Views", "Shared", "_Layout.cshtml"));
        Assert.Contains("~/_content/PEMS.UI/pems-command-palette.js", layout);
        Assert.Contains("~/_content/PEMS.UI/pems-command-palette.css", layout);
        Assert.Contains("data-pems-command-palette-trigger", layout);

        var js = File.ReadAllText(RepoFile("PEMS.UI", "wwwroot", "pems-command-palette.js"));
        Assert.DoesNotMatch(@"https?://", js);   // offline: no external call
        foreach (var key in Regex.Matches(layout, @"Localizer\[""(Palette_\w+)""\]").Select(m => m.Groups[1].Value).Distinct())
        {
            Assert.Contains($"name=\"{key}\"", File.ReadAllText(RepoFile("PEMS.Web", "Resources", "SharedResource.resx")));
            Assert.Contains($"name=\"{key}\"", File.ReadAllText(RepoFile("PEMS.Web", "Resources", "SharedResource.fa.resx")));
        }
    }

    // ---------------------------------------------------------------- (2) the central check

    private sealed class SpyProvider : ISearchableEntityProvider
    {
        public SpyProvider(string type, SearchAccessRule access, params GlobalSearchResultItemDto[] items)
        {
            EntityType = type;
            Access = access;
            Items = items.ToList();
        }

        public string EntityType { get; }
        public string DisplayName => EntityType;
        public SearchAccessRule Access { get; }
        public List<GlobalSearchResultItemDto> Items { get; }
        public int Calls { get; private set; }
        public Exception? Throw { get; init; }

        public Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchAsync(string query, int page, int pageSize, int? projectId)
        {
            Calls++;
            if (Throw != null) throw Throw;
            return Task.FromResult((Items.Take(pageSize).ToList(), Items.Count));
        }
    }

    private static GlobalSearchResultItemDto Item(string label, string? url, int score = 50) =>
        new() { Label = label, Url = url, Score = score };

    private static FakeCurrentUserContext User(params string[] roles) =>
        new() { UserId = 7, EmployeeId = 7, Roles = roles.ToList() };

    [Fact]
    public async Task DeniedPermission_ProviderIsNotRun()
    {
        var vendors = new SpyProvider("Vendor", SearchAccessRule.Permission("Vendors"), Item("ACME", "/Vendor/Details/1"));
        var perms = new FakePermissionService();
        perms.Denied.Add(("Vendors", "View"));
        var service = new GlobalSearchService(new[] { vendors }, perms, User("Viewer"));

        var groups = await service.SearchEverywhereAsync("ACME");

        Assert.Empty(groups);
        Assert.Equal(0, vendors.Calls);   // the module is not even queried
    }

    [Fact]
    public async Task GrantedPermission_ResultsAreReturned()
    {
        var vendors = new SpyProvider("Vendor", SearchAccessRule.Permission("Vendors"), Item("ACME", "/Vendor/Details/1"));
        var service = new GlobalSearchService(new[] { vendors }, new FakePermissionService(), User("Viewer"));

        var group = Assert.Single(await service.SearchEverywhereAsync("ACME"));
        Assert.Equal("Vendor", group.EntityType);
        Assert.Equal("/Vendor/Details/1", Assert.Single(group.Items).Url);
    }

    [Fact]
    public async Task RoleRule_NeedsOneOfTheRoles()
    {
        var rule = SearchAccessRule.Roles(SystemRoles.SystemAdmin, SystemRoles.EngineeringManager);
        var p = new SpyProvider("Staff", rule, Item("Ali", "/Staff/1"));

        Assert.Empty(await new GlobalSearchService(new[] { p }, new FakePermissionService(), User(SystemRoles.Viewer)).SearchEverywhereAsync("Ali"));
        Assert.Single(await new GlobalSearchService(new[] { p }, new FakePermissionService(), User(SystemRoles.EngineeringManager)).SearchEverywhereAsync("Ali"));
    }

    [Fact]
    public async Task AnonymousUser_GetsNothing_EvenForAnyUserRules()
    {
        var p = new SpyProvider("Equipment", SearchAccessRule.AnyUser(), Item("P-101", "/Equipment/Details/1"));
        var service = new GlobalSearchService(new[] { p }, new FakePermissionService(), new FakeCurrentUserContext());

        Assert.Empty(await service.SearchEverywhereAsync("P-101"));
        Assert.Equal(0, p.Calls);
    }

    [Fact]
    public async Task LookupOnlyProviders_AreNotInThePalette()
    {
        var p = new SpyProvider("Employee", SearchAccessRule.AnyUser() with { Navigable = false }, Item("Sara", "/Employee/1"));
        var service = new GlobalSearchService(new[] { p }, new FakePermissionService(), User("Viewer"));

        Assert.Empty(await service.SearchEverywhereAsync("Sara"));
        Assert.Equal(0, p.Calls);
    }

    [Fact]
    public async Task ResultsWithoutALocalLink_AreDropped()
    {
        var p = new SpyProvider("Notification", SearchAccessRule.AnyUser(),
            Item("no link", null), Item("external", "https://example.org/x"), Item("protocol relative", "//evil/x"),
            Item("backslash", "/\\evil"), Item("local", "/Notification/Index"));
        var service = new GlobalSearchService(new[] { p }, new FakePermissionService(), User("Viewer"));

        var item = Assert.Single(Assert.Single(await service.SearchEverywhereAsync("link")).Items);
        Assert.Equal("local", item.Label);
    }

    [Fact]
    public async Task ShortQuery_RunsNothing()
    {
        var p = new SpyProvider("Equipment", SearchAccessRule.AnyUser(), Item("P", "/e/1"));
        var service = new GlobalSearchService(new[] { p }, new FakePermissionService(), User("Viewer"));

        Assert.Empty(await service.SearchEverywhereAsync(" p "));
        Assert.Equal(0, p.Calls);
    }

    [Fact]
    public async Task OneFailingProvider_DoesNotHideTheOthers()
    {
        var broken = new SpyProvider("Broken", SearchAccessRule.AnyUser()) { Throw = new InvalidOperationException("db down") };
        var ok = new SpyProvider("Equipment", SearchAccessRule.AnyUser(), Item("P-101", "/Equipment/Details/1"));
        var service = new GlobalSearchService(new ISearchableEntityProvider[] { broken, ok }, new FakePermissionService(), User("Viewer"));

        Assert.Equal("Equipment", Assert.Single(await service.SearchEverywhereAsync("P-101")).EntityType);
    }

    // ---------------------------------------------------------------- (3) the types the models declare

    private sealed class SpyTypes(params TypedSearch[] types) : ITypedSearch
    {
        public List<(string Type, bool Pick)> Asked { get; } = [];
        public Task<IReadOnlyList<TypedSearch>> TypesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<TypedSearch>>(types);
        public Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchTypeAsync(string type, string query, int page, int pageSize, int? projectId, bool pick, CancellationToken ct = default)
        {
            Asked.Add((type, pick));
            return Task.FromResult((new List<GlobalSearchResultItemDto> { Item(type + " 1", "/x/1") }, 1));
        }
    }

    [Fact]
    public async Task A_type_of_a_model_is_a_group_with_its_own_title_and_icon_and_a_picker_type_is_not()
    {
        var types = new SpyTypes(new TypedSearch("Vendor", "Vendors", "bi-building", true), new TypedSearch("Employee", "Employees", null, false));
        var service = new GlobalSearchService([], new FakePermissionService(), User("Viewer"), typed: types);

        var group = Assert.Single(await new CommandPaletteService(service, new KeyLocalizer()).SearchAsync("ab"));

        Assert.Equal(("Vendor", "Vendors", "bi-building"), (group.Type, group.Title, group.Icon));
        Assert.Equal([("Vendor", false)], types.Asked);   // the palette asks with the reader's right
    }

    [Fact]
    public async Task A_picker_asks_one_type_and_an_unknown_type_is_named()
    {
        var types = new SpyTypes(new TypedSearch("Employee", "Employees", null, false));
        var service = new GlobalSearchService([], new FakePermissionService(), User("Viewer"), typed: types);

        Assert.Equal(1, (await service.SearchAsync("employee", "a")).TotalCount);
        Assert.Equal([("employee", true)], types.Asked);
        Assert.Contains("Employee", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync("Boat", "a"))).Message);
    }

    [Fact]
    public async Task Without_a_signed_in_user_no_type_is_asked()
    {
        var types = new SpyTypes(new TypedSearch("Vendor", "Vendors", null, true));

        Assert.Empty(await new GlobalSearchService([], new FakePermissionService(), new FakeCurrentUserContext(), typed: types).SearchEverywhereAsync("ab"));
        Assert.Empty(types.Asked);
    }

    // ---------------------------------------------------------------- (4) actions

    private static PEMS.Tests.TestSupport.StubDefinitionStore ModuleActions() => new(new[] { "correspondence", "documents", "work", "assets", "supply", "workspace" }
        .Select(m => new PEMS.Application.Definitions.PublishedDefinition("module", m, "core", 1, PEMS.Tests.TestSupport.ShippedDefinitions.ContainerPayload("module", m).ToJsonString(), "h")).ToArray());

    [Fact]
    public async Task Actions_FollowThePermissionOfTheirPage()
    {
        var perms = new FakePermissionService();
        perms.Denied.Add(("WorkOrder", "Create"));
        perms.Denied.Add(("Contracts", "Create"));
        var search = new GlobalSearchService(Array.Empty<ISearchableEntityProvider>(), perms, User("Viewer"));
        var palette = new CommandPaletteService(search, new KeyLocalizer(), ModuleActions());

        var urls = (await palette.ActionsAsync(new FakeUrl(), "/Home", "light")).Select(a => a.Url).ToList();

        Assert.DoesNotContain("/WorkOrder/Create", urls);
        Assert.DoesNotContain("/Contract/Create", urls);
        Assert.Contains("/MaterialRequisition/Create", urls);
        Assert.Contains("/Letter/Create", urls);
        Assert.DoesNotContain(urls, u => u.Contains("theme=light"));   // the current theme is not offered again
    }

    [Fact]
    public async Task A_module_action_of_the_settings_follows_the_permission_it_names()   // SCRUM-1250 (wave 2g): New VDR item is module data
    {
        var store = new PEMS.Tests.TestSupport.StubDefinitionStore(new PEMS.Application.Definitions.PublishedDefinition("model", "vdr.item", "core", 1,
            PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "vdr.item").ToJsonString(), "h"));   // SCRUM-1250 (wave 3, E6): the palette action is the model's
        var denied = new FakePermissionService();
        denied.Denied.Add(("VDR", "Create"));
        var without = new CommandPaletteService(new GlobalSearchService(Array.Empty<ISearchableEntityProvider>(), denied, User("Viewer")), new KeyLocalizer(), store);
        var with = new CommandPaletteService(new GlobalSearchService(Array.Empty<ISearchableEntityProvider>(), new FakePermissionService(), User("Viewer")), new KeyLocalizer(), store);

        Assert.DoesNotContain("/VDR/Create", (await without.ActionsAsync(new FakeUrl(), "/Home", "light")).Select(a => a.Url));
        var action = Assert.Single((await with.ActionsAsync(new FakeUrl(), "/Home", "light")).Where(a => a.Url == "/VDR/Create"));
        Assert.Equal("bi-journal-plus", action.Icon);
    }

    [Fact]
    public async Task Actions_ReturnUrlMustBeLocal()
    {
        var search = new GlobalSearchService(Array.Empty<ISearchableEntityProvider>(), new FakePermissionService(), User("Viewer"));
        var palette = new CommandPaletteService(search, new KeyLocalizer());

        var urls = (await palette.ActionsAsync(new FakeUrl(), "https://evil.example/x", "light")).Select(a => a.Url).ToList();

        Assert.DoesNotContain(urls, u => u.Contains("evil"));
    }

    private sealed class KeyLocalizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] => new(name, name + ":" + string.Join(",", arguments));
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => Array.Empty<LocalizedString>();
    }

    private sealed class FakeUrl : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new();

        public string? Action(UrlActionContext a)
        {
            var path = "/" + a.Controller + "/" + a.Action;
            var query = a.Values == null ? "" : string.Join("&", a.Values.GetType().GetProperties()
                .Where(p => p.Name != "area" && p.GetValue(a.Values) != null)
                .Select(p => p.Name + "=" + Uri.EscapeDataString(p.GetValue(a.Values)!.ToString()!)));
            return query.Length == 0 ? path : path + "?" + query;
        }

        public string? Content(string? contentPath) => contentPath?.TrimStart('~');
        public bool IsLocalUrl(string? url) => url != null && url.StartsWith('/') && !url.StartsWith("//");
        public string? Link(string? routeName, object? values) => null;
        public string? RouteUrl(UrlRouteContext routeContext) => null;
    }

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.slnx"))) dir = dir.Parent;
        return Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray());
    }
}
