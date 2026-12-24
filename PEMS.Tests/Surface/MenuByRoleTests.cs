using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Web.Definitions;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1387: the shipped side menu for every shipped role, over the world of the surface tests (the shipped definitions, permission sets and grants): each link a role sees opens for it, and no
/// link with a place that the role may open is missing. What is asked here is the check of the address itself, never the menu's own answer.
/// </summary>
[Collection(SurfaceCollection.Name)]
public sealed class MenuByRoleTests(SurfaceFixture fixture)
{
    private SurfaceWorld World => fixture.World;

    private async Task<IReadOnlyList<NavigationMenuItemDto>> MenuAsync()
        => await World.Services.GetRequiredService<PEMS.Application.Interfaces.INavigationMenuService>().GetMenuAsync();

    private async Task<bool?> OpensAsync(NavigationMenuItemDto link, IReadOnlyCollection<string> roles)
    {
        var path = await ModelAddresses.HostOfAsync(World.Services, link.ExternalPath) ?? link.ExternalPath ?? "";
        if (!path.StartsWith("/p/", StringComparison.Ordinal) && !path.StartsWith("/f/", StringComparison.Ordinal)) return null;
        return await World.Pipeline().MayOpenAsync(new PipelineRequest(path[1] == 'p' ? "page" : "form", path[3..].Split('?', '/')[0], SurfaceWorld.AppKey, SurfaceWorld.Culture, roles));
    }

    [Fact]
    public async Task Every_link_a_role_sees_opens_and_none_the_role_has_the_right_to_is_missing()
    {
        var items = await MenuAsync();
        var links = items.Where(i => i.Kind == NavigationMenuItemKinds.Link).ToList();
        var problems = new List<string>();
        foreach (var role in await fixture.Extractor.KnownRolesAsync())
        {
            string[] roles = role == SurfaceExtractor.Nothing ? [] : [role];
            var seen = await World.MenuVisibility.KeysAsync(items, roles);
            foreach (var link in links)
            {
                var opens = await OpensAsync(link, roles);
                if (seen.Contains(link.Key) && opens == false) problems.Add($"{role}: {link.Key} shows and {link.ExternalPath} refuses");
                // a page with a right of its own that lets the role in, in an entry without a condition: the link has to be there
                if (!seen.Contains(link.Key) && opens == true && link.VisibilityRule == NavigationVisibilityRules.Always && await OpensAsync(link, []) == false && Reachable(items, link))
                    problems.Add($"{role}: {link.Key} is missing and {link.ExternalPath} opens");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>Every submenu above the link is switched on (a submenu shipped hidden waits for an administrator).</summary>
    private static bool Reachable(IReadOnlyList<NavigationMenuItemDto> items, NavigationMenuItemDto link)
        => link.ParentKey is null || items.FirstOrDefault(i => i.Key == link.ParentKey) is { } parent && Reachable(items, parent);

    [Fact]
    public async Task No_role_sees_a_submenu_without_a_link()
    {
        var items = await MenuAsync();
        foreach (var role in new[] { "SystemAdmin", "Viewer", "WH.Storekeeper", "MNT.Expert" })
        {
            var keys = await World.MenuVisibility.KeysAsync(items, [role]);
            var seen = items.Where(i => keys.Contains(i.Key)).ToList();
            Assert.All(seen.Where(i => i.Kind != NavigationMenuItemKinds.Link), group => Assert.Contains(seen, i => i.ParentKey == group.Key));
        }
    }

    [Fact]
    public async Task A_user_without_a_role_sees_the_home_page_and_the_own_work_only()
        => Assert.Equal("home mywork", string.Join(' ', (await World.MenuVisibility.KeysAsync(await MenuAsync(), [])).Order(StringComparer.Ordinal)));
}
