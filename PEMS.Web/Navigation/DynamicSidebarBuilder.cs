using System.Globalization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;

namespace PEMS.Web.Navigation;

/// <summary>یک گره رندرشدنی سایدبار برای کاربر جاری (فقط آیتم‌های نمایان؛ بخش/زیرتیتر خالی حذف شده‌اند).</summary>
public sealed class SidebarNode
{
    public string Key { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Icon { get; init; }
    public string? Href { get; init; }
    public bool OpenInNewTab { get; init; }
    public bool IsActive { get; set; }
    public string? BadgeKey { get; init; }
    public string BadgeTone { get; init; } = "primary";
    public List<SidebarNode> Children { get; } = new();

    public bool IsSection => Kind == NavigationMenuItemKinds.Section;
    public bool IsSubheading => Kind == NavigationMenuItemKinds.Subheading;
    public IEnumerable<SidebarNode> Descendants() => Children.SelectMany(c => new[] { c }.Concat(c.Descendants()));

    /// <summary>B12 (SCRUM-1142): the inputs of the registered sidebar component (<c>&lt;pems-sidebar&gt;</c>) for this node and its children.</summary>
    public PEMS.UI.Components.SidebarNodeOptions ToOptions() => new()
    {
        Key = Key, Kind = Kind, Title = Title, Icon = Icon, Href = Href, NewTab = OpenInNewTab, Active = IsActive,
        Badge = BadgeKey, BadgeTone = BadgeTone, Children = Children.Select(c => c.ToOptions()).ToList()
    };
}

/// <summary>درخواست جاری برای تعیین آیتم فعال.</summary>
public sealed record SidebarRouteContext(string? Area, string Controller, string Action, string? RequestPath = null);

/// <summary>
/// ساخت سایدبار داده‌محور برای کاربر جاری: ساختار، عنوان، پیوند و آیتم فعال از ردیف‌های منو، و اینکه چه چیزی دیده می‌شود از <see cref="MenuVisibility"/>.
/// Hidden ≠ Unauthorized: این کلاس هیچ درخواستی را رد نمی‌کند.
/// </summary>
public class DynamicSidebarBuilder(INavigationMenuService menu, MenuVisibility visibility, PEMS.Application.Definitions.HydrationCache? cache = null,
    PEMS.Application.Definitions.ModuleSwitch? modules = null)
{
    /// <summary>SCRUM-575: how long the visible items of a permission set are shared; a change of the menu clears them at once, a change of a role or an
    /// administrator override shows within this delay.</summary>
    public const int MenuCacheSeconds = 60;

    public async Task<List<SidebarNode>> BuildAsync(IReadOnlyList<string> roles, SidebarRouteContext route,
        Func<NavigationMenuItemDto, string?> href, Func<string, string> localize)
    {
        var items = await menu.GetMenuAsync();
        // SCRUM-575: what is visible is worked out once per permission set (roles) and shared; the structure, the titles, the links and the active item are
        // still made for this request
        var visible = cache is null
            ? await visibility.KeysAsync(items, roles)
            : await cache.GetOrAddAsync(PEMS.Application.Definitions.HydrationCache.Key("menu", roles, "-", "sidebar:" + items.Count),
                TimeSpan.FromSeconds(MenuCacheSeconds), () => visibility.KeysAsync(items, roles));
        var byParent = items.ToLookup(i => i.ParentKey ?? "");
        var isFa = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";

        List<SidebarNode> BuildLevel(string parentKey, int depth)
        {
            var nodes = new List<SidebarNode>();
            if (depth > MenuVisibility.MaxDepth) return nodes;   // دفاع در برابر داده‌ی نادرست (چرخه)
            foreach (var item in byParent[parentKey])
            {
                if (!visible.Contains(item.Key)) continue;
                // SCRUM-1023: an item of a switched-off module (by its key, or by a link to one of its definitions) is not shown, even when it was synced
                // before the module was switched off
                if (modules is { Any: true } && (modules.IsDisabled(item.Key)
                    || (item.Kind == NavigationMenuItemKinds.Link && modules.IsDisabledPath(href(item))))) continue;

                var badge = NavigationBadges.Find(item.BadgeKey);
                var node = new SidebarNode
                {
                    Key = item.Key,
                    Kind = item.Kind,
                    Title = Title(item, isFa, localize),
                    Icon = item.Icon,
                    Href = item.Kind == NavigationMenuItemKinds.Link ? href(item) : null,
                    OpenInNewTab = item.OpenInNewTab,
                    BadgeKey = badge?.Key,
                    BadgeTone = badge?.Tone ?? "primary"
                };

                if (item.Kind != NavigationMenuItemKinds.Link)
                {
                    node.Children.AddRange(BuildLevel(item.Key, depth + 1));
                    // بخش/زیرتیتر بدون هیچ پیوند نمایان رندر نمی‌شود (تیتر بدون آیتم گمراه‌کننده است)
                    if (!node.Descendants().Any(d => d.Kind == NavigationMenuItemKinds.Link)) continue;
                }
                nodes.Add(node);
            }
            return nodes;
        }

        var roots = BuildLevel("", 0);
        MarkActive(roots, items, route);
        return roots;
    }

    /// <summary>عنوان: جایگزین مدیر به زبان جاری، وگرنه کلید بومی‌سازی پیش‌فرض.</summary>
    public static string Title(NavigationMenuItemDto item, bool isFa, Func<string, string> localize)
    {
        var custom = isFa ? item.TitleFa : item.TitleEn;
        return !string.IsNullOrWhiteSpace(custom) ? custom! : localize(item.TitleKey);
    }

    /// <summary>The links the request is on and everything above them are active.</summary>
    private static void MarkActive(List<SidebarNode> roots, IReadOnlyList<NavigationMenuItemDto> items, SidebarRouteContext route)
    {
        var visible = roots.SelectMany(r => new[] { r }.Concat(r.Descendants())).Where(n => n.Kind == NavigationMenuItemKinds.Link)
            .Select(n => n.Key).ToHashSet();
        var active = ActiveLinkKeys(items.Where(i => visible.Contains(i.Key)).ToList(), route);
        bool Visit(SidebarNode node) => node.IsActive = node.Children.Count(Visit) > 0 || active.Contains(node.Key);
        foreach (var r in roots) Visit(r);
    }

    /// <summary>
    /// SCRUM-1387: the open entry is found by its page: the link whose path is the longest beginning of the request's path. A link an administrator added
    /// to a route (controller and action) is active on that route.
    /// </summary>
    public static HashSet<string> ActiveLinkKeys(IReadOnlyList<NavigationMenuItemDto> links, SidebarRouteContext route)
    {
        var keys = links.Where(l => l.Controller != null && Eq(l.Controller, route.Controller) && Eq(l.Area, route.Area)
            && Eq(l.Action ?? "Index", route.Action)).Select(l => l.Key).ToHashSet();
        var path = PageOf(route.RequestPath ?? "");
        var best = links.Where(l => !string.IsNullOrEmpty(l.ExternalPath)).Select(l => (l.Key, Path: PageOf(l.ExternalPath!)))
            .Where(l => l.Path.Length > 1 && (Eq(path, l.Path) || path.StartsWith(l.Path + "/", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(l => l.Path.Length).FirstOrDefault();
        if (best.Key is not null) keys.Add(best.Key);
        return keys;
    }

    /// <summary>The page a path opens, without its host: <c>/p/shop.order</c>, <c>/f/shop.order/5</c> and <c>/shop/order</c> are the page, the form and the
    /// slug address of one thing.</summary>
    private static string PageOf(string path)
    {
        var p = path.Split('?')[0].TrimEnd('/');
        return p.StartsWith("/p/", StringComparison.Ordinal) || p.StartsWith("/f/", StringComparison.Ordinal) ? p[2..].Replace('.', '/') : p;
    }

    private static bool Eq(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
}
