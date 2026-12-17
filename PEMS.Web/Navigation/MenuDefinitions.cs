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

// SCRUM-590: the menu is a definition. A new page appears in the sidebar by a shipped (migrator feed) <c>menu</c> definition only: no code, no controller. The kind validates the feed; MenuDefinitions turns it into the
// records NavigationMenuService.SyncDefaultsAsync already knows, so the ownership rule stays the one of the sidebar (what the product ships is updated, what an administrator changed - order, parent, icon, title, visibility
// switch - is never touched, a custom item with the same key is never taken over) and visibility is the rule language of the sidebar (Perm:Module.Action, RoleAction, Role, Flag, Always, with & and |).

/// <summary>
/// The <c>menu</c> definition: <c>{ "items": [ { "key": "stock.list", "parent": "warehouse", "kind": "link", "order": 120, "title": { "en": "Stock", "fa": "موجودی" }, "icon": "bi-box",
/// "rule": "Perm:Stock.View", "page": "stock.list" } ] }</c>. A link points at exactly one of <c>page</c> (/p/key), <c>form</c> (/f/key) or <c>url</c> (a path of this site); a section or subheading has no target.
/// </summary>
public sealed class MenuDefinitionKind : IDefinitionKind
{
    public const int MaxItems = 200;
    private static readonly Regex KeyShape = new("^[a-z0-9]+([._-][a-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly HashSet<string> ItemProperties = new(StringComparer.Ordinal) { "key", "parent", "kind", "order", "titleKey", "title", "icon", "rule", "page", "form", "url", "newTab", "badge", "activeControllers", "activeArea", "hidden" };
    private static readonly Regex Identifier = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["link"] = NavigationMenuItemKinds.Link, ["section"] = NavigationMenuItemKinds.Section, ["subheading"] = NavigationMenuItemKinds.Subheading,
    };

    public string Key => "menu";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A menu is an object.")];
        foreach (var p in root) if (p.Key is not ("items" or "visibility")) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a menu."));
        if (root["visibility"] is { } visibility) MenuVisibilityCatalog.Validate(visibility, errors);
        if (root["items"] is not JsonArray items || items.Count == 0) { errors.Add(new("/items", "required", "Def_Err_Required", "A menu has at least one item.")); return errors; }
        if (items.Count > MaxItems) errors.Add(new("/items", "too-many", "Def_Err_Range", $"A menu definition has at most {MaxItems} items."));

        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i++)
        {
            var at = $"/items/{i}";
            if (items[i] is not JsonObject item) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An item is an object.")); continue; }
            foreach (var p in item) if (!ItemProperties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a menu item."));

            var key = DataSourceDefinitionKind.Str(item["key"]);
            if (key is null || key.Length > 80 || !KeyShape.IsMatch(key)) errors.Add(new($"{at}/key", "invalid-key", "Def_Err_Key", "key is lower-case letters, digits and . _ - (at most 80)."));
            else if (!keys.Add(key)) errors.Add(new($"{at}/key", "duplicate", "Def_Err_Duplicate", $"The key '{key}' is used twice."));
            if (item["parent"] is { } parent && (DataSourceDefinitionKind.Str(parent) is not { } pk || !KeyShape.IsMatch(pk) || pk == key)) errors.Add(new($"{at}/parent", "invalid-key", "Def_Err_Key", "parent is the key of another item."));

            var kind = DataSourceDefinitionKind.Str(item["kind"]);
            if (kind is null || !Kinds.ContainsKey(kind)) errors.Add(new($"{at}/kind", "unknown-kind", "Def_Err_Kind", "kind is link, section or subheading."));
            if (!(item["order"] is JsonValue ov && ov.TryGetValue<int>(out var order) && order is >= 0 and <= 100000)) errors.Add(new($"{at}/order", "range", "Def_Err_Range", "order is a whole number from 0 to 100000."));

            var hasTitle = item["title"] is not null;
            if (hasTitle) DataSourceDefinitionKind.CheckLabel(item["title"], $"{at}/title", errors);
            // SCRUM-1250: a link to a page may leave its title out: it shows the page's title (MenuDefinitions.WithPageTitles)
            if (!hasTitle && string.IsNullOrWhiteSpace(DataSourceDefinitionKind.Str(item["titleKey"])) && !(kind == "link" && item["page"] is not null)) errors.Add(new($"{at}/title", "required", "Def_Err_Required", "An item has a title (both languages) or a titleKey."));

            if (item["icon"] is { } icon && !NavigationMenuService.IsValidIcon(DataSourceDefinitionKind.Str(icon))) errors.Add(new($"{at}/icon", "invalid-icon", "Def_Err_Type", "icon is a Bootstrap icon name such as bi-box."));
            foreach (var problem in NavigationRuleEvaluator.Validate(DataSourceDefinitionKind.Str(item["rule"]))) errors.Add(new($"{at}/rule", "invalid-rule", "Def_Err_Type", $"rule: {problem}. Visibility follows the permission rules of the sidebar (for example Perm:Module.Action)."));

            var targets = new[] { "page", "form", "url" }.Where(t => item[t] is not null).ToList();
            if (kind == "link")
            {
                if (targets.Count != 1) errors.Add(new($"{at}/page", "target", "Def_Err_Required", "A link points at exactly one of page, form or url."));
                else if (DataSourceDefinitionKind.Str(item[targets[0]]) is not { } target) errors.Add(new($"{at}/{targets[0]}", "wrong-type", "Def_Err_Type", $"{targets[0]} is text."));
                else if (targets[0] == "url" ? !target.StartsWith('/') || target.StartsWith("//") || target.Contains('\\') || target.Length > 300 : !KeyShape.IsMatch(target))
                    errors.Add(new($"{at}/{targets[0]}", "invalid-target", "Def_Err_Redirect", targets[0] == "url" ? "url is a path of this site (starts with one /)." : $"{targets[0]} is the key of a definition."));
            }
            else if (targets.Count > 0) errors.Add(new($"{at}/{targets[0]}", "target", "Def_Err_Overlap", "A section or subheading has no target."));
            if (item["newTab"] is { } nt && !(nt is JsonValue nv && nv.TryGetValue<bool>(out _))) errors.Add(new($"{at}/newTab", "wrong-type", "Def_Err_Type", "newTab is true or false."));
            // B12 (SCRUM-1114): the route names that also mark the item active (comma separated) and the area that marks a section active
            if (item["activeControllers"] is { } ac && (DataSourceDefinitionKind.Str(ac) is not { } acs || acs.Length > 1000 || acs.Split(',').Any(c => !Identifier.IsMatch(c.Trim()))))
                errors.Add(new($"{at}/activeControllers", "wrong-type", "Def_Err_Type", "activeControllers is a comma separated list of names such as WorkOrder,Permit."));
            // B12 (SCRUM-1142): an item shipped hidden is inserted switched off; an administrator shows it from the navigation menu page
            if (item["hidden"] is { } hd && !(hd is JsonValue hv && hv.TryGetValue<bool>(out _))) errors.Add(new($"{at}/hidden", "wrong-type", "Def_Err_Type", "hidden is true or false."));
            if (item["activeArea"] is { } aa && (DataSourceDefinitionKind.Str(aa) is not { } aas || !Identifier.IsMatch(aas)))
                errors.Add(new($"{at}/activeArea", "wrong-type", "Def_Err_Type", "activeArea is a name such as Admin."));
        }
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        try
        {
            return (JsonNode.Parse(payloadJson) as JsonObject)?["items"] is JsonArray items
                ? items.OfType<JsonObject>().SelectMany(i => new[] { ("page", "page"), ("form", "form") }
                    .Where(t => DataSourceDefinitionKind.Str(i[t.Item1]) is not null).Select(t => new DefinitionRef(t.Item2, DataSourceDefinitionKind.Str(i[t.Item1])!, "menu-link"))).ToList()
                : [];
        }
        catch (JsonException) { return []; }
    }
}

public static class MenuDefinitions
{
    /// <summary>
    /// SCRUM-1250 (before: the module menus written in code, SCRUM-1246): the menu with every link to a page that names no title given its page's title (<paramref name="pageTitle"/>: the published title JSON,
    /// null when the page is not published, for example its module is switched off). Such a link is left out when its page has no title, as the sidebar would hide it anyway. The menu itself
    /// when nothing is missing.
    /// </summary>
    public static async Task<PublishedDefinition> WithPageTitlesAsync(PublishedDefinition menu, Func<string, Task<string?>> pageTitle)
    {
        if (JsonNode.Parse(menu.PayloadJson) is not JsonObject root || root["items"] is not JsonArray items
            || !items.OfType<JsonObject>().Any(i => i["title"] is null && i["titleKey"] is null && DataSourceDefinitionKind.Str(i["page"]) is not null)) return menu;
        var titled = new JsonArray();
        foreach (var node in items)
        {
            if (node is JsonObject item && item["title"] is null && item["titleKey"] is null && DataSourceDefinitionKind.Str(item["page"]) is { } page)
            {
                if (await pageTitle(page) is not { } title) continue;
                var copy = (JsonObject)item.DeepClone();
                copy["title"] = JsonNode.Parse(title);
                titled.Add((JsonNode)copy);
                continue;
            }
            titled.Add(node?.DeepClone());
        }
        root["items"] = titled;
        return menu with { PayloadJson = root.ToJsonString() };
    }

    /// <summary>The menu items of the published <c>menu</c> definitions, as the records the sidebar sync takes (an invalid definition is skipped: the store only holds valid ones).</summary>
    public static IReadOnlyList<NavigationMenuItemDefinition> From(IEnumerable<PublishedDefinition> published)
    {
        var result = new List<NavigationMenuItemDefinition>();
        foreach (var definition in published.OrderBy(d => d.AppKey, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal))
        {
            if (JsonNode.Parse(definition.PayloadJson) is not JsonObject root || root["items"] is not JsonArray items) continue;
            foreach (var item in items.OfType<JsonObject>())
            {
                var kind = Normalize(DataSourceDefinitionKind.Str(item["kind"]));
                var title = item["title"]?.Deserialize<TranslatableText>(PemsJson.Options);
                var en = title?.Texts.GetValueOrDefault("en");
                var target = DataSourceDefinitionKind.Str(item["page"]) is { } page ? "/p/" + page : DataSourceDefinitionKind.Str(item["form"]) is { } form ? "/f/" + form : DataSourceDefinitionKind.Str(item["url"]);
                result.Add(new NavigationMenuItemDefinition(
                    Key: DataSourceDefinitionKind.Str(item["key"])!, ParentKey: DataSourceDefinitionKind.Str(item["parent"]), Kind: kind,
                    SortOrder: item["order"] is JsonValue ov && ov.TryGetValue<int>(out var order) ? order : 0,
                    TitleKey: DataSourceDefinitionKind.Str(item["titleKey"]) ?? en ?? DataSourceDefinitionKind.Str(item["key"])!,
                    Icon: DataSourceDefinitionKind.Str(item["icon"]), VisibilityRule: DataSourceDefinitionKind.Str(item["rule"]) ?? NavigationVisibilityRules.Always,
                    ExternalPath: kind == NavigationMenuItemKinds.Link ? target : null,
                    OpenInNewTab: item["newTab"] is JsonValue nv && nv.TryGetValue<bool>(out var tab) && tab,
                    BadgeKey: DataSourceDefinitionKind.Str(item["badge"]),
                    ExtraActiveControllers: DataSourceDefinitionKind.Str(item["activeControllers"]), ActiveArea: DataSourceDefinitionKind.Str(item["activeArea"]),
                    HiddenByDefault: item["hidden"] is JsonValue hv && hv.TryGetValue<bool>(out var hidden) && hidden,
                    TitleEn: en, TitleFa: title?.Texts.GetValueOrDefault("fa")));
            }
        }
        return result;
    }

    private static string Normalize(string? kind) => kind switch
    {
        "section" => NavigationMenuItemKinds.Section, "subheading" => NavigationMenuItemKinds.Subheading, _ => NavigationMenuItemKinds.Link,
    };
}

/// <summary>
/// B12 (SCRUM-1114, audit G10): the optional <c>visibility</c> block of a menu definition: the keys an administrator overrides per role on the navigation visibility page,
/// in the order that page shows them. <c>{ "modules": [ { "key": "CmmsIntegration", "titleKey": "CmmsIntegration" } ], "items": [ { "module": "CmmsIntegration", "key": "WorkOrder",
/// "resource": "WorkOrder", "titleKey": "Work Order", "subgroup": "Maintenance Planning" } ] }</c>. <c>resource</c> is the permission resource whose View right gives the item's default
/// (null: no default, the item stays visible unless overridden). The sidebar sync does not read this block; NavigationCatalog does.
/// </summary>
public sealed record MenuVisibilityCatalog(IReadOnlyList<MenuVisibilityModule> Modules, IReadOnlyList<MenuVisibilityItem> Items)
{
    private static readonly Regex Name = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private static readonly HashSet<string> ModuleProperties = new(StringComparer.Ordinal) { "key", "titleKey" };
    private static readonly HashSet<string> ItemProperties = new(StringComparer.Ordinal) { "module", "key", "resource", "titleKey", "subgroup" };

    public static readonly MenuVisibilityCatalog Empty = new([], []);

    internal static void Validate(JsonNode visibility, List<DefinitionFieldError> errors)
    {
        if (visibility is not JsonObject v) { errors.Add(new("/visibility", "wrong-type", "Def_Err_Type", "visibility is an object.")); return; }
        foreach (var p in v) if (p.Key is not ("modules" or "items")) errors.Add(new("/visibility/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of visibility."));
        var modules = new HashSet<string>(StringComparer.Ordinal);
        Each(v["modules"], "/visibility/modules", ModuleProperties, (m, at) =>
        {
            if (DataSourceDefinitionKind.Str(m["key"]) is not { } key || !Name.IsMatch(key) || !modules.Add(key)) errors.Add(new($"{at}/key", "invalid-key", "Def_Err_Key", "key is a unique name such as CmmsIntegration."));
            if (string.IsNullOrWhiteSpace(DataSourceDefinitionKind.Str(m["titleKey"]))) errors.Add(new($"{at}/titleKey", "required", "Def_Err_Required", "A module has a titleKey."));
        }, errors);
        var items = new HashSet<string>(StringComparer.Ordinal);
        Each(v["items"], "/visibility/items", ItemProperties, (i, at) =>
        {
            if (DataSourceDefinitionKind.Str(i["module"]) is not { } module || !modules.Contains(module)) errors.Add(new($"{at}/module", "invalid-key", "Def_Err_Key", "module is the key of one of the modules."));
            if (DataSourceDefinitionKind.Str(i["key"]) is not { } key || !Name.IsMatch(key) || !items.Add(key)) errors.Add(new($"{at}/key", "invalid-key", "Def_Err_Key", "key is a unique name such as WorkOrder."));
            if (i["resource"] is { } r && (DataSourceDefinitionKind.Str(r) is not { } rs || !Name.IsMatch(rs))) errors.Add(new($"{at}/resource", "wrong-type", "Def_Err_Type", "resource is null or a permission resource name."));
            if (string.IsNullOrWhiteSpace(DataSourceDefinitionKind.Str(i["titleKey"]))) errors.Add(new($"{at}/titleKey", "required", "Def_Err_Required", "An item has a titleKey."));
            if (i["subgroup"] is { } sg && string.IsNullOrWhiteSpace(DataSourceDefinitionKind.Str(sg))) errors.Add(new($"{at}/subgroup", "wrong-type", "Def_Err_Type", "subgroup is text."));
        }, errors);
    }

    private static void Each(JsonNode? list, string at, HashSet<string> properties, Action<JsonObject, string> check, List<DefinitionFieldError> errors)
    {
        if (list is null) return;
        if (list is not JsonArray array) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A list is expected.")); return; }
        for (var i = 0; i < array.Count; i++)
        {
            if (array[i] is not JsonObject o) { errors.Add(new($"{at}/{i}", "wrong-type", "Def_Err_Type", "An entry is an object.")); continue; }
            foreach (var p in o) if (!properties.Contains(p.Key)) errors.Add(new($"{at}/{i}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property here."));
            check(o, $"{at}/{i}");
        }
    }

    /// <summary>Reads the block of a menu payload (an absent block is empty).</summary>
    public static MenuVisibilityCatalog From(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root || root["visibility"] is not JsonObject v) return Empty;
        var modules = (v["modules"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(m => new MenuVisibilityModule(DataSourceDefinitionKind.Str(m["key"])!, DataSourceDefinitionKind.Str(m["titleKey"])!)).ToList();
        var items = (v["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(i => new MenuVisibilityItem(DataSourceDefinitionKind.Str(i["module"])!, DataSourceDefinitionKind.Str(i["key"])!, DataSourceDefinitionKind.Str(i["resource"]),
                DataSourceDefinitionKind.Str(i["titleKey"])!, DataSourceDefinitionKind.Str(i["subgroup"]))).ToList();
        return new MenuVisibilityCatalog(modules, items);
    }
}

public sealed record MenuVisibilityModule(string Key, string TitleKey);

public sealed record MenuVisibilityItem(string Module, string Key, string? Resource, string TitleKey, string? Subgroup);

/// <summary>
/// SCRUM-767: writes the items of every published <c>menu</c> definition into the sidebar (the ownership rule of
/// <c>INavigationMenuService.SyncDefaultsAsync</c> is unchanged). The application runs it at start; SCRUM-1272: the publish of a menu runs it
/// (<see cref="PEMS.Web.Definitions.ModuleDataOnPublish"/>), so a menu entry a package brings shows without a restart once its draft is published.
/// </summary>
public static class SidebarMenuSync
{
    public static async Task<int> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var store = services.GetRequiredService<IDefinitionStore>();
        var items = await ItemsAsync(store, services.GetService<ModuleSwitch>(), ct);
        return await services.GetRequiredService<PEMS.Application.Interfaces.INavigationMenuService>().SyncDefaultsAsync(items, ct, NavigationMenuDefaults.RetiredKeys);
    }

    /// <summary>
    /// The sidebar items the sync writes: those of every published menu (SCRUM-1250: a module's menu is the <c>menu</c> section of its container, served as <c>{module}-menu</c>; a menu row
    /// an administrator changed wins; a switched-off module's is hidden by the store), its links to pages titled by their pages, and a derived section per module with models.
    /// </summary>
    public static async Task<IReadOnlyList<NavigationMenuItemDefinition>> ItemsAsync(IDefinitionStore store, ModuleSwitch? modules, CancellationToken ct = default)
    {
        var menus = new List<PublishedDefinition>();
        foreach (var menu in await store.ListPublishedAsync("menu", ct: ct))
            if (modules?.IsDisabled(menu.Key) != true)   // a switched-off module has no menu: its pages are hidden, and so is its menu
                menus.Add(await MenuDefinitions.WithPageTitlesAsync(menu, async page => (await store.GetPublishedAsync("page", page, ct: ct))?.TitleJson));
        var stored = menus.Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        // SCRUM-1258: plus one menu m.menu per module with models: the module's section and a link to /m/x for every model (shown to who may read it); a stored m.menu wins
        var models = (await store.ListPublishedAsync(SlugKinds.Model, ct: ct)).Select(d => PEMS.Web.Definitions.ModelInfo.From(d)).OfType<PEMS.Web.Definitions.ModelInfo>().ToList();
        // SCRUM-1270: a module that keeps a written menu section (m-menu, a row or its container's menu section) gets no derived one, so its links are not shown twice (trap T1)
        var written = menus.Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        if (models.Count > 0)
            foreach (var generated in PEMS.Web.Definitions.ModelDefaults.Menus(await store.ListPublishedAsync(SlugKinds.Module, ct: ct), models, stored))
                if (modules?.IsDisabled(generated.Key) != true && !written.Contains(generated.Key.Split('.')[0] + "-menu")) menus.Add(generated);
        return MenuDefinitions.From(menus)
            .GroupBy(f => f.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }
}
