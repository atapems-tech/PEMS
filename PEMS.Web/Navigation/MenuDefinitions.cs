using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.DTOs;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Navigation;

// SCRUM-590, SCRUM-1387: the menu is made of definitions: a module writes its submenus, a model or a screen its place (MenuSection serves both as menu
// definitions). A new page appears in the side menu with its own definition only. The kind checks them when they load; MenuDefinitions turns them into the
// records NavigationMenuService.SyncDefaultsAsync knows, so the ownership rule stays: what the product ships is updated, what an administrator changed
// (order, parent, icon, title, visibility switch) is never touched. Who sees an entry is worked out by MenuVisibility.

/// <summary>
/// The <c>menu</c> definition: <c>{ "items": [ { "key": "stock.list", "parent": "warehouse", "kind": "link", "order": 120, "title": { "en": "Stock", "fa":
/// "موجودی" }, "icon": "bi-box",
/// "page": "stock.list" } ] }</c>. A link points at exactly one of <c>page</c> (/p/key), <c>form</c> (/f/key), <c>model</c> or <c>screen</c> (its slug
/// address) or <c>url</c> (a path of this site); a section or subheading has no target. <c>permission</c> or <c>roles</c> is an own condition, only for
/// what the page cannot know.
/// </summary>
public sealed class MenuDefinitionKind : IDefinitionKind
{
    public const int MaxItems = 200;
    private static readonly Regex KeyShape = new("^[a-z0-9]+([._-][a-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly Regex Right = new(@"^[A-Za-z][A-Za-z0-9-]*(\.[A-Za-z][A-Za-z0-9-]*)+$", RegexOptions.Compiled);
    private static readonly string[] Kinds = ["link", "section", "subheading"];

    public string Key => MenuSection.Kind;

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A menu is an object.")];
        // "visibility" and the names of MenuSection.Obsolete were written in older versions; a customized menu may still have them, nothing reads them but
        // the fallbacks of MenuDefinitions.From
        foreach (var p in root) if (p.Key is not ("items" or "visibility")) errors.Unknown("/" + p.Key, $"'{p.Key}' is not a property of a menu.");
        if (root["items"] is not JsonArray items || items.Count == 0) { errors.Required("/items", "A menu has at least one item."); return errors; }
        if (items.Count > MaxItems) errors.Add(new("/items", "too-many", "Def_Err_Range", $"A menu definition has at most {MaxItems} items."));

        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i++)
        {
            var at = $"/items/{i}";
            if (items[i] is not JsonObject item) { errors.WrongType(at, "An item is an object."); continue; }
            foreach (var p in item)
                if (!MenuSection.ItemProperties.Contains(p.Key)) errors.Unknown($"{at}/{p.Key}", $"'{p.Key}' is not a property of a menu item.");
            CheckPlace(item, at, keys, errors);
            CheckLook(item, at, errors);
            CheckCondition(item, at, errors);
        }
        return errors;
    }

    private static void CheckPlace(JsonObject item, string at, HashSet<string> keys, List<DefinitionFieldError> errors)
    {
        var key = Str(item["key"]);
        if (key is null || key.Length > 80 || !KeyShape.IsMatch(key))
            errors.Add(new($"{at}/key", "invalid-key", "Def_Err_Key", "key is lower-case letters, digits and . _ - (at most 80)."));
        else if (!keys.Add(key)) errors.Duplicate($"{at}/key", $"The key '{key}' is used twice.");
        if (item["parent"] is { } parent && (Str(parent) is not { } pk || !KeyShape.IsMatch(pk) || pk == key))
            errors.Add(new($"{at}/parent", "invalid-key", "Def_Err_Key", "The submenu is the key of another item."));
        if (!(item["order"] is JsonValue ov && ov.TryGetValue<int>(out var order) && order is >= 0 and <= 100000))
            errors.OutOfRange($"{at}/order", "order is a whole number from 0 to 100000.");

        var kind = Str(item["kind"]);
        if (!Kinds.Contains(kind)) errors.Add(new($"{at}/kind", "unknown-kind", "Def_Err_Kind", "kind is link, section or subheading."));
        var targets = MenuSection.Targets.Where(t => item[t] is not null).ToList();
        if (kind != "link")
        {
            if (targets.Count > 0) errors.Add(new($"{at}/{targets[0]}", "target", "Def_Err_Overlap", "A section or subheading has no target."));
        }
        else if (targets.Count != 1)
            errors.Add(new($"{at}/page", "target", "Def_Err_Required", "A link points at exactly one of page, form, model, screen or url."));
        else if (Str(item[targets[0]]) is not { } target) errors.WrongType($"{at}/{targets[0]}", $"{targets[0]} is text.");
        else if (targets[0] == "url" ? !target.StartsWith('/') || target.StartsWith("//") || target.Contains('\\') || target.Length > 300
            : !KeyShape.IsMatch(target))
            errors.Add(new($"{at}/{targets[0]}", "invalid-target", "Def_Err_Redirect",
                targets[0] == "url" ? "url is a path of this site (starts with one /)." : $"{targets[0]} is the key of a definition."));
    }

    private static void CheckLook(JsonObject item, string at, List<DefinitionFieldError> errors)
    {
        // SCRUM-1250: a link may leave its title out: it shows the title of what it opens (MenuDefinitions.WithTitlesAsync)
        if (item["title"] is not null) DataSourceDefinitionKind.CheckLabel(item["title"], $"{at}/title", errors);
        else if (item["titleKey"] is null && MenuSection.Targets.All(t => t == "url" || item[t] is null))
            errors.Required($"{at}/title", "An item has a title in both languages.");
        if (item["icon"] is { } icon && !NavigationMenuService.IsValidIcon(Str(icon)))
            errors.Add(new($"{at}/icon", "invalid-icon", "Def_Err_Type", "icon is a Bootstrap icon name such as bi-box."));
        foreach (var flag in new[] { "newTab", "hidden" })
            if (item[flag] is { } f && !(f is JsonValue v && v.TryGetValue<bool>(out _))) errors.WrongType($"{at}/{flag}", $"{flag} is true or false.");
    }

    private static void CheckCondition(JsonObject item, string at, List<DefinitionFieldError> errors)
    {
        if (item["permission"] is { } permission && !(Str(permission)?.Split('|').All(r => Right.IsMatch(r)) ?? false))
            errors.Add(new($"{at}/permission", "invalid-rule", "Def_Err_Type", "permission is a right such as Stock.View, or several with | between them."));
        if (item["roles"] is { } roles && !(roles is JsonArray { Count: > 0 } list && list.All(r => Str(r) is { } role && !role.Contains('|'))))
            errors.WrongType($"{at}/roles", "roles is a list of role names.");
        if (item["permission"] is not null && item["roles"] is not null) errors.Overlap($"{at}/roles", "An entry has a permission or roles, not both.");
        if (MenuDefinitions.Condition(item).Length > 400)
            errors.Add(new($"{at}/roles", "too-long", "Def_Err_Range", "The condition of an entry is too long; use a permission."));
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        try
        {
            return (JsonNode.Parse(payloadJson) as JsonObject)?["items"] is JsonArray items
                ? items.OfType<JsonObject>().Select(MenuDefinitions.TargetOf).OfType<(string Kind, string Key)>().Where(t => t.Kind != "url")
                    .Select(t => new DefinitionRef(t.Kind, t.Key, "menu-link")).ToList()
                : [];
        }
        catch (JsonException) { return []; }
    }
}

public static class MenuDefinitions
{
    /// <summary>What a link points at: the kind of target (<see cref="MenuSection.Targets"/>) and its key or path; null for an item without one.</summary>
    internal static (string Kind, string Key)? TargetOf(JsonObject item)
        => MenuSection.Targets.FirstOrDefault(t => item[t] is not null) is { } target && Str(item[target]) is { } key ? (target, key) : null;

    /// <summary>The address a target opens.</summary>
    private static string Address((string Kind, string Key) target) => target.Kind switch
    {
        "page" => "/p/" + target.Key,
        "form" => "/f/" + target.Key,
        "url" => target.Key,
        _ => "/" + target.Key.Replace('.', '/'),
    };

    /// <summary>The own condition of an item as the sidebar row keeps it: <c>Role:A|Role:B</c>, <c>Perm:A.View|Perm:B.View</c>, the rule of a menu written
    /// before SCRUM-1387, or <c>Always</c>.</summary>
    internal static string Condition(JsonObject item)
        => item["roles"] is JsonArray roles ? string.Join('|', roles.Select(r => "Role:" + Str(r)))
            : Str(item["permission"]) is { } permission ? string.Join('|', permission.Split('|').Select(p => "Perm:" + p))
            : Str(item["rule"]) ?? NavigationVisibilityRules.Always;

    /// <summary>
    /// SCRUM-1250: the menu with every link that names no title given the title of what it opens (<paramref name="titleOf"/>: the published title JSON of a
    /// page, form, model or screen, null when it is not published, for example its module is switched off). Such a link is left out then, as the side menu
    /// would hide it anyway.
    /// </summary>
    public static async Task<PublishedDefinition> WithTitlesAsync(PublishedDefinition menu, Func<string, string, Task<string?>> titleOf)
    {
        if (JsonNode.Parse(menu.PayloadJson) is not JsonObject root || root["items"] is not JsonArray items) return menu;
        var titled = new JsonArray();
        foreach (var node in items)
        {
            var copy = node?.DeepClone();
            if (copy is JsonObject item && item["title"] is null && item["titleKey"] is null && TargetOf(item) is { } target)
            {
                if (await titleOf(target.Kind, target.Key) is not { } title) continue;
                item["title"] = JsonNode.Parse(title);
            }
            titled.Add(copy);
        }
        root["items"] = titled;
        return menu with { PayloadJson = root.ToJsonString() };
    }

    /// <summary>
    /// The menu items of the published <c>menu</c> definitions, as the records the sidebar sync takes. Of two items with one key the first wins: a menu a
    /// module or an administrator writes before the place of a model or a screen; it takes the own condition of that place, which says what the page cannot
    /// know.
    /// </summary>
    public static IReadOnlyList<NavigationMenuItemDefinition> From(IEnumerable<PublishedDefinition> published)
        => published.OrderBy(d => d.Key.Contains('.')).ThenBy(d => d.AppKey, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal)
            .SelectMany(d => (JsonNode.Parse(d.PayloadJson) as JsonObject)?["items"] is JsonArray items ? items.OfType<JsonObject>().Select(Item) : [])
            .GroupBy(i => i.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First() with { VisibilityRule = g.Last().VisibilityRule }).ToList();

    private static NavigationMenuItemDefinition Item(JsonObject item)
    {
        var kind = Str(item["kind"]) switch
        {
            "section" => NavigationMenuItemKinds.Section, "subheading" => NavigationMenuItemKinds.Subheading, _ => NavigationMenuItemKinds.Link,
        };
        var title = item["title"]?.Deserialize<TranslatableText>(PemsJson.Options);
        var (key, en) = (Str(item["key"])!, title?.Texts.GetValueOrDefault("en"));
        return new NavigationMenuItemDefinition(
            Key: key, ParentKey: Str(item["parent"]), Kind: kind,
            SortOrder: item["order"] is JsonValue ov && ov.TryGetValue<int>(out var order) ? order : 0,
            TitleKey: Str(item["titleKey"]) ?? en ?? key,
            Icon: Str(item["icon"]), VisibilityRule: kind == NavigationMenuItemKinds.Link ? Condition(item) : NavigationVisibilityRules.Always,
            ExternalPath: TargetOf(item) is { } target ? Address(target) : null,
            OpenInNewTab: Is(item["newTab"]), BadgeKey: Str(item["badge"]), HiddenByDefault: Is(item["hidden"]),
            TitleEn: en, TitleFa: title?.Texts.GetValueOrDefault("fa"));
    }

    private static bool Is(JsonNode? flag) => flag is JsonValue v && v.TryGetValue<bool>(out var on) && on;
}

/// <summary>
/// SCRUM-767: writes the items of every published <c>menu</c> definition into the sidebar (the ownership rule of
/// <c>INavigationMenuService.SyncDefaultsAsync</c> is unchanged). The application runs it at start; SCRUM-1272: the publish of a definition the menu is
/// made of runs it (<see cref="ModuleDataOnPublish"/>), so a menu entry shows without a restart.
/// </summary>
public static class SidebarMenuSync
{
    /// <summary><paramref name="changed"/>: what a publish changed; its edits of the menu win over an older change of an administrator.</summary>
    public static async Task<int> ApplyAsync(IServiceProvider services, CancellationToken ct = default, IReadOnlyList<ChangedDefinition>? changed = null)
    {
        var (store, modules) = (services.GetRequiredService<IDefinitionStore>(), services.GetService<ModuleSwitch>());
        var items = await ItemsAsync(store, modules, ct);
        if (items.Count == 0) return 0;   // no definition was read: what the menu shows stays
        return await services.GetRequiredService<PEMS.Application.Interfaces.INavigationMenuService>().SyncDefaultsAsync(items, ct, whole: true,
            before: changed is null ? null : await ItemsAsync(store, modules, ct, changed));
    }

    /// <summary>
    /// The sidebar items the sync writes: those of every published menu (the submenus of the modules, the places of the models and screens; a menu row an
    /// administrator changed wins). A switched-off module has none: its pages are hidden, and so is its menu.
    /// With <paramref name="undo"/>: the items as they were before those changes.
    /// </summary>
    public static async Task<IReadOnlyList<NavigationMenuItemDefinition>> ItemsAsync(IDefinitionStore store, ModuleSwitch? modules,
        CancellationToken ct = default, IReadOnlyList<ChangedDefinition>? undo = null)
    {
        var old = (undo ?? []).GroupBy(c => (c.Kind, c.Key)).ToDictionary(g => g.Key, g => g.Select(c => c.Before).FirstOrDefault(b => b is not null));
        var menus = new List<PublishedDefinition>();
        foreach (var menu in await store.ListPublishedAsync(MenuSection.Kind, ct: ct))
        {
            if (modules?.IsDisabled(menu) == true) continue;
            if (!old.TryGetValue((menu.Kind, menu.Key), out var was)) was = null;
            else if (was is null) continue;   // the change added it
            menus.Add(await MenuDefinitions.WithTitlesAsync(was is null ? menu : menu with { PayloadJson = was.PayloadJson },
                async (kind, key) => old.TryGetValue((kind, key), out var target) ? target?.TitleJson : await TitleAsync(store, kind, key, ct)));
        }
        return MenuDefinitions.From(menus);
    }

    /// <summary>The title of what a link opens; a slug address may be a page made from the model or the screen, so its own title is asked first, then the
    /// page's.</summary>
    private static async Task<string?> TitleAsync(IDefinitionStore store, string kind, string key, CancellationToken ct)
        => (await store.GetPublishedAsync(kind, key, ct: ct))?.TitleJson
            ?? (kind is DefinitionSections.Model or DefinitionSections.Screen ? (await store.GetPublishedAsync("page", key, ct: ct))?.TitleJson : null);
}
