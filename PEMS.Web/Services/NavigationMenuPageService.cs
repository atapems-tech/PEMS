using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Web.Navigation;
using PEMS.Web.Resources;

namespace PEMS.Web.Services;

public sealed class NavigationMenuPageService(INavigationMenuService menu, IActionDescriptorCollectionProvider actions, IStringLocalizer<SharedResource> l,
    IServiceProvider services) : INavigationMenuPageService
{
    private string TitleOf(NavigationMenuItemDto i, string? culture)
        => DynamicSidebarBuilder.Title(i, string.Equals(culture, "fa", StringComparison.OrdinalIgnoreCase), k => l[k]);

    public async Task<List<NavigationMenuRowDto>> RowsAsync(string? culture)
    {
        var all = await menu.GetAllForAdminAsync();
        var byParent = all.ToLookup(i => i.ParentKey ?? "");
        var rows = new List<NavigationMenuRowDto>();
        void Add(string parent, int depth)
        {
            var siblings = byParent[parent].ToList();
            for (var n = 0; n < siblings.Count; n++)
            {
                var i = siblings[n];
                rows.Add(new NavigationMenuRowDto
                {
                    Key = i.Key, ParentKey = i.ParentKey, Depth = depth, Title = string.Concat(Enumerable.Repeat("— ", depth))
                        + TitleOf(i, culture), Kind = i.Kind, IsActive = i.IsActive, IsSystem = i.IsSystem, VisibilityRule = i.VisibilityRule,
                        Badge = BadgeTitle(i.BadgeKey), IsFirst = n == 0, IsLast = n == siblings.Count - 1,
                    Route = i.ExternalPath ?? (i.Controller == null ? null : $"{(string.IsNullOrEmpty(i.Area) ? "" : i.Area + "/")}{i.Controller}/{i.Action}"),
                    // a link of a definition follows the rights of its page
                    NoPermissionSignal = i.Kind == NavigationMenuItemKinds.Link && i.ExternalPath is null
                        && i.VisibilityRule == NavigationVisibilityRules.Always
                });
                if (depth < 3) Add(i.Key, depth + 1);
            }
        }
        Add("", 0);
        // items whose parent no longer exists stay visible (they can be moved to a valid parent)
        var shown = rows.Select(r => r.Key).ToHashSet();
        rows.AddRange(all.Where(i => !shown.Contains(i.Key))
            .Select(i => new NavigationMenuRowDto { Key = i.Key, ParentKey = i.ParentKey, Title = TitleOf(i, culture), Kind = i.Kind, IsActive = i.IsActive,
            IsSystem = i.IsSystem, VisibilityRule = i.VisibilityRule, Badge = BadgeTitle(i.BadgeKey), IsFirst = true, IsLast = true }));
        return rows;
    }

    private string? BadgeTitle(string? key) => string.IsNullOrEmpty(key) ? null : NavigationBadges.Find(key) is { } b ? l[b.TitleKey].Value : key;

    public async Task<List<NavigationOptionRowDto>> ParentOptionsAsync(string? culture)
    {
        return (await menu.GetAllForAdminAsync()).Where(p => p.Kind != NavigationMenuItemKinds.Link)
            .Select(p => new NavigationOptionRowDto { Value = p.Key, Label = (p.ParentKey != null ? "— " : "") + TitleOf(p, culture) }).ToList();
    }

    public async Task<List<NavigationOptionRowDto>> PermissionOptionsAsync()
        => (await menu.GetViewPermissionNamesAsync()).Select(p => new NavigationOptionRowDto { Value = p, Label = p }).ToList();

    /// <summary>The badges of every entry, then those an entry of the menu names itself (labelled with the entry), so a save keeps them.</summary>
    public async Task<List<NavigationOptionRowDto>> BadgeOptionsAsync()
        => NavigationBadges.All.Select(b => new NavigationOptionRowDto { Value = b.Key, Label = l[b.TitleKey] })
            .Concat((await menu.GetAllForAdminAsync()).Where(i => !string.IsNullOrEmpty(i.BadgeKey) && NavigationBadges.All.All(b => b.Key != i.BadgeKey))
                .DistinctBy(i => i.BadgeKey)
                .Select(i => new NavigationOptionRowDto { Value = i.BadgeKey!,
                    Label = TitleOf(i, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) })).ToList();

    public async Task<List<NavigationMenuItemFormRowDto>> ItemOfAsync(string key)
    {
        var item = (await menu.GetAllForAdminAsync()).FirstOrDefault(i => i.Key == key);
        return item == null ? []
            : [new NavigationMenuItemFormRowDto { Key = item.Key, ParentKey = item.ParentKey, TitleEn = item.TitleEn, TitleFa = item.TitleFa, Icon = item.Icon,
            BadgeKey = item.BadgeKey, IsActive = item.IsActive, RowVersion = item.RowVersion }];
    }

    public async Task<NavigationMenuResult> SaveAsync(NavigationMenuItemEditInput input)
    {
        if (input.BadgeKey != null && NavigationBadges.Find(input.BadgeKey) == null) return NavigationMenuResult.Fail("Nav_Err_Badge");
        var result = await menu.UpdateAsync(input);
        if (!result.Success) return result;
        // an emptied title is the one of the definition again
        if (string.IsNullOrWhiteSpace(input.TitleEn) || string.IsNullOrWhiteSpace(input.TitleFa)) await SidebarMenuSync.ApplyAsync(services);
        return NavigationMenuResult.Ok() with { Error = "Nav_Saved" };
    }

    public async Task<NavigationMenuResult> MoveAsync(string key, bool up) => await menu.MoveAsync(key, up);

    public async Task<NavigationMenuResult> AddLinkAsync(NavigationMenuCustomLinkInput input)
    {
        var permissions = await menu.GetViewPermissionNamesAsync();
        var result = await menu.AddCustomLinkAsync(input, p => Task.FromResult(permissions.Contains(p)), RouteExists);
        return result.Success ? NavigationMenuResult.Ok() with { Error = "Nav_Saved" } : result;
    }

    public async Task<NavigationMenuResult> DeleteAsync(string key)
    {
        var result = await menu.DeleteCustomAsync(key);
        return result.Success ? NavigationMenuResult.Ok() with { Error = "Nav_Deleted" } : result;
    }

    /// <summary>An internal route is valid only when a real GET action exists in this application (in that area).</summary>
    public bool RouteExists(string? area, string controller, string action) =>
        actions.ActionDescriptors.Items.OfType<ControllerActionDescriptor>().Any(d =>
            string.Equals(d.ControllerName, controller, StringComparison.OrdinalIgnoreCase)
            && string.Equals(d.ActionName, action, StringComparison.OrdinalIgnoreCase)
            && string.Equals(d.RouteValues.TryGetValue("area", out var a) ? a ?? "" : "", area ?? "", StringComparison.OrdinalIgnoreCase)
            && !d.EndpointMetadata.OfType<Microsoft.AspNetCore.Routing.HttpMethodMetadata>().Any(m => !m.HttpMethods.Contains("GET")));
}
