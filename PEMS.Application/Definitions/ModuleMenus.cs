using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1246: the sidebar section of each module is generated, not shipped as a <c>{module}-menu</c> file. A link to a page takes its title from the page and its rule from the
/// module (<see cref="Section.Rule"/>); its key is the page key plus the module's <see cref="Section.LinkSuffix"/>. Only what a page cannot say is written here: order, icon,
/// subheadings, links to other modules, a stricter rule, a title other than the page title. The result is the same <c>menu</c> payload the files held, so the sidebar sync,
/// the administrator's changes in NavigationMenuItems and the visibility rules work as before. A stored <c>menu</c> definition of the same key always wins over the generated one.
/// </summary>
public static partial class ModuleMenus
{
    /// <summary>The section of a module: its key is the module key, the menu definition key is <c>{module}-menu</c>.</summary>
    public sealed record Section(string Module, string Rule, int Order, string Title, string? Icon, string MenuTitle, bool Hidden, string LinkSuffix, Item[] Items)
    {
        public string MenuKey => Module + "-menu";
    }

    /// <summary>One entry under a section: a link (to a page, a form or a url) or a subheading. Null means "from the page or the section".</summary>
    public sealed record Item(int Order, string Kind = "link", string? Page = null, string? Key = null, string? Parent = null, string? Icon = null, string? Rule = null,
        string? Url = null, string? Form = null, string? Title = null, bool Hidden = false);

    /// <summary>Every module section, as written in code.</summary>
    public static IReadOnlyList<Section> All => Sections;

    private static readonly Lazy<HashSet<string>> MenuKeys = new(() => Sections.Select(s => s.MenuKey).ToHashSet(StringComparer.Ordinal));

    /// <summary>True when <paramref name="menuKey"/> is the key of a generated module menu.</summary>
    public static bool Has(string menuKey) => MenuKeys.Value.Contains(menuKey);

    /// <summary>
    /// The generated menu definitions whose key is not in <paramref name="stored"/>; <paramref name="pageTitle"/> gives the published title JSON of a page (null when the page is not
    /// published, for example its module is switched off: a link that needs the page's title is then left out, as the sidebar would hide it anyway).
    /// </summary>
    public static async Task<IReadOnlyList<PublishedDefinition>> GenerateAsync(ISet<string> stored, Func<string, Task<string?>> pageTitle)
    {
        var result = new List<PublishedDefinition>();
        foreach (var section in Sections)
        {
            if (stored.Contains(section.MenuKey)) continue;
            var items = new JsonArray { SectionItem(section) };
            foreach (var item in section.Items)
            {
                var title = item.Title ?? (item.Page is null ? null : await pageTitle(item.Page));
                if (title is null) continue;
                items.Add(LinkItem(section, item, title));
            }
            var payload = new JsonObject { ["items"] = items }.ToJsonString();
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("generated:" + section.MenuKey + ":" + payload))).ToLowerInvariant();
            result.Add(new PublishedDefinition("menu", section.MenuKey, RegisteredDefinitions.AppKey, 1, payload, hash, section.MenuTitle));
        }
        return result;
    }

    private static JsonObject SectionItem(Section s)
    {
        var o = new JsonObject { ["key"] = s.Module, ["kind"] = "section", ["order"] = s.Order, ["title"] = JsonNode.Parse(s.Title), ["rule"] = s.Rule };
        if (s.Icon is not null) o["icon"] = s.Icon;
        if (s.Hidden) o["hidden"] = true;
        return o;
    }

    private static JsonObject LinkItem(Section s, Item i, string titleJson)
    {
        var o = new JsonObject
        {
            ["key"] = i.Key ?? i.Page + s.LinkSuffix,
            ["parent"] = i.Parent ?? s.Module,
            ["kind"] = i.Kind,
            ["order"] = i.Order,
            ["title"] = JsonNode.Parse(titleJson),
            ["rule"] = i.Rule ?? s.Rule,
        };
        if (i.Icon is not null) o["icon"] = i.Icon;
        if (i.Page is not null) o["page"] = i.Page;
        if (i.Url is not null) o["url"] = i.Url;
        if (i.Form is not null) o["form"] = i.Form;
        if (i.Hidden) o["hidden"] = true;
        return o;
    }
}
