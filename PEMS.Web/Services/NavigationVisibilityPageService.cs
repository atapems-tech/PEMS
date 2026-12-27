using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Web.Navigation;
using PEMS.Web.Resources;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Web.Services;

/// <summary>SCRUM-637, SCRUM-1387: the nodes are the entries of the side menu itself (the key of a node is the key of its entry), so an entry a definition
/// brings can be set per role at once.</summary>
public sealed class NavigationVisibilityPageService(INavigationMenuService menu, MenuVisibility visibility, INavigationVisibilityOverrideService overrides,
    RoleManager<ApplicationRole> roles,
    UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> l) : INavigationVisibilityPageService
{
    private sealed record Node(NavigationMenuItemDto Item, string Section, string Title);

    /// <summary>The entries of the menu in its order, each with the titles of its section and of itself.</summary>
    private async Task<List<Node>> TreeAsync()
    {
        var isFa = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
        var byParent = (await menu.GetMenuAsync()).ToLookup(i => i.ParentKey ?? "");
        var nodes = new List<Node>();
        void Add(string parent, string? section, int depth)
        {
            foreach (var item in byParent[parent])
            {
                var title = DynamicSidebarBuilder.Title(item, isFa, k => l[k]);
                nodes.Add(new Node(item, section ?? title, title));
                if (depth < MenuVisibility.MaxDepth) Add(item.Key, section ?? title, depth + 1);
            }
        }
        Add("", null, 0);
        return nodes;
    }

    public async Task<List<NavigationVisibilityRowDto>> RoleRowsAsync(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName)) return [];
        var role = roleName.Trim();
        var nodes = await TreeAsync();
        var items = nodes.Select(n => n.Item).ToList();
        var (byDefault, effective) = (await visibility.KeysAsync(items, [role], withOverrides: false), await visibility.KeysAsync(items, [role]));
        var set = (await overrides.GetOverridesForRoleNamesAsync([role])).Where(o => o.ItemKey is null)
            .ToDictionary(o => o.ModuleKey, o => o.IsVisible, StringComparer.Ordinal);
        return nodes.Select(n => new NavigationVisibilityRowDto
        {
            RoleName = role, Node = n.Item.Key, ModuleKey = n.Section, ItemKey = n.Item.ParentKey is null ? string.Empty
                : n.Title, DefaultVisible = byDefault.Contains(n.Item.Key),
            Override = set.TryGetValue(n.Item.Key, out var visible) ? visible ? "Show" : "Hide"
                : string.Empty, EffectiveVisible = effective.Contains(n.Item.Key),
            Source = n.Item.VisibilityRule == NavigationVisibilityRules.Always ? n.Item.ExternalPath ?? string.Empty : n.Item.VisibilityRule
        }).ToList();
    }

    /// <summary>What a user sees is what any of the roles of the user shows (the union, as the side menu works it out); the source lists the roles that
    /// show the node.</summary>
    public async Task<List<NavigationVisibilityRowDto>> UserRowsAsync(int userId)
    {
        var user = await users.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture));
        if (user == null) return [];
        var rows = new List<NavigationVisibilityRowDto>();
        foreach (var role in (await users.GetRolesAsync(user)).OrderBy(r => r)) rows.AddRange(await RoleRowsAsync(role));
        return rows.GroupBy(r => r.Node).Select(g => new NavigationVisibilityRowDto
        {
            UserId = userId, Node = g.Key, ModuleKey = g.First().ModuleKey, ItemKey = g.First().ItemKey, DefaultVisible = g.Any(r => r.DefaultVisible),
            Override = string.Join(",", g.Where(r => r.Override.Length > 0).Select(r => r.RoleName + ":" + r.Override)),
                EffectiveVisible = g.Any(r => r.EffectiveVisible),
            Source = string.Join(",", g.Where(r => r.EffectiveVisible).Select(r => r.RoleName))
        }).ToList();
    }

    public async Task<List<NavigationNodeRowDto>> NodesAsync()
        => (await TreeAsync())
            .Select(n => new NavigationNodeRowDto { Node = n.Item.Key, Label = n.Item.ParentKey is null ? n.Title : n.Section + " / " + n.Title }).ToList();

    public async Task<List<NavigationOverridesRowDto>> OverridesOfRoleAsync(string roleName)
    {
        var rows = await RoleRowsAsync(roleName);
        return [new NavigationOverridesRowDto { RoleName = roleName,
            Cells = string.Join(",", rows.Where(r => r.Override != string.Empty).Select(r => r.Node + "|" + r.Override)) }];
    }

    /// <summary>The ticked cells are the overrides of the role; a node with no ticked cell goes back to its default (the override is cleared).</summary>
    public async Task<NavigationSaveResult> SetRoleOverridesAsync(string roleName, string? cells, string? actingUser)
    {
        var role = await roles.FindByNameAsync(roleName ?? string.Empty);
        if (role == null) return new NavigationSaveResult(false, T("این نقش وجود ندارد.", "The role does not exist."));
        var wanted = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var cell in (cells ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = cell.Split('|');
            if (parts.Length == 2 && (parts[1] is "Show" or "Hide")) wanted[parts[0]] = parts[1];      // a node ticked as Show and Hide: the last one wins
        }
        foreach (var row in await RoleRowsAsync(role.Name!))
        {
            var state = wanted.GetValueOrDefault(row.Node, string.Empty);
            if (state == row.Override) continue;
            if (state == string.Empty) await overrides.ClearOverrideAsync(role.Id, row.Node, null);
            else await overrides.SetOverrideAsync(role.Id, row.Node, null, state == "Show", null, actingUser ?? "system");
        }
        return new NavigationSaveResult(true, null);
    }
}
