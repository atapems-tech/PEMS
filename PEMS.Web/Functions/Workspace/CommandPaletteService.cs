using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using PEMS.Application.Interfaces;
using PEMS.Web.Controllers;
using PEMS.Web.Resources;
using PEMS.Web.Navigation;

namespace PEMS.Web.Functions.Workspace;

/// <summary>A palette entry as the browser receives it (records and actions share it).</summary>
public sealed record CommandPaletteItem(string Label, string? Sub, string Url, string Icon);

/// <summary>Results of one entity type.</summary>
public sealed record CommandPaletteGroup(string Type, string Title, string Icon, int Total, IReadOnlyList<CommandPaletteItem> Items);

/// <summary>
/// SCRUM-64: builds what the command palette and the /GlobalSearch page show. Records come from
/// <see cref="IGlobalSearchService.SearchEverywhereAsync"/> (only providers whose access rule the user passes, each with its
/// row scope); actions come from <see cref="CommandPaletteActions"/> filtered by the same rule check. Controllers only call this.
/// </summary>
public sealed class CommandPaletteService
{
    private static readonly IReadOnlyDictionary<string, string> GroupIcons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Attachment"] = "bi-paperclip", ["Contract"] = "bi-file-earmark-text", ["Discipline"] = "bi-diagram-3",
        ["DocumentRevision"] = "bi-clock-history", ["EngineeringDocument"] = "bi-file-earmark-richtext", ["Equipment"] = "bi-gear",
        ["EquipmentTag"] = "bi-tag", ["Letter"] = "bi-envelope-paper",
        ["MaterialRequisition"] = "bi-cart", ["Notification"] = "bi-bell", ["PartCatalogueRequest"] = "bi-box-seam",
        ["Project"] = "bi-kanban", ["SparePart"] = "bi-nut", ["TechnicalQuery"] = "bi-question-circle",
        ["Vendor"] = "bi-building", ["WorkOrder"] = "bi-tools",
    };

    private readonly IGlobalSearchService _search;
    private readonly CommandPaletteActions _actions;
    private readonly IStringLocalizer<SharedResource> _text;
    private readonly PEMS.Application.Definitions.IDefinitionStore? _definitions;

    public CommandPaletteService(IGlobalSearchService search, CommandPaletteActions actions, IStringLocalizer<SharedResource> text, PEMS.Application.Definitions.IDefinitionStore? definitions = null)
    {
        _definitions = definitions;
        _search = search;
        _actions = actions;
        _text = text;
    }

    public async Task<IReadOnlyList<CommandPaletteGroup>> SearchAsync(string? query, IUrlHelper url, int perType = 5, CancellationToken ct = default)
    {
        var groups = await _search.SearchEverywhereAsync(query ?? "", perType, ct);
        return groups.Select(g =>
        {
            var icon = GroupIcons.TryGetValue(g.EntityType, out var i) ? i : "bi-search";
            var items = g.Items.Select(x => new CommandPaletteItem(x.Label, SearchResultText.SubLabel(x, _text), url.Content("~" + x.Url), x.Icon ?? icon)).ToList();
            return new CommandPaletteGroup(g.EntityType, GroupTitle(g.EntityType), icon, g.TotalCount, items);
        }).ToList();
    }

    public async Task<IReadOnlyList<CommandPaletteItem>> ActionsAsync(IUrlHelper url, string? returnUrl, string currentTheme)
    {
        var list = new List<CommandPaletteItem>();
        foreach (var a in _actions.All)
            if (await _search.IsAllowedAsync(a.Access))
                list.Add(new CommandPaletteItem(a.Title ?? _text["Palette_Action_" + a.Key], null, a.Url ?? url.Action(a.Action, a.Controller, new { area = "" })!, a.Icon));
        // SCRUM-1250 (wave 2g): the actions the modules name in their settings (group paletteActions: url, icon, title, and the permission the page needs, else any user), by the same rule check
        if (_definitions is not null)
        {
            var language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? "fa" : "en";
            foreach (var action in await PEMS.Application.Definitions.ModuleSettings.ListAsync(_definitions, PEMS.Application.Definitions.ModuleSettings.PaletteActions))
            {
                var permission = (action["permission"]?.GetValue<string>() ?? "").Split('.', 2);
                var rule = permission.Length == 2 ? PEMS.Application.DTOs.SearchAccessRule.Permission(permission[0], permission[1]) : PEMS.Application.DTOs.SearchAccessRule.AnyUser();
                if (await _search.IsAllowedAsync(rule))
                    list.Add(new CommandPaletteItem(PEMS.Application.Definitions.ModuleSettings.Text(action["title"], language), null, action["url"]!.GetValue<string>(), action["icon"]!.GetValue<string>()));
            }
        }
        // SCRUM-1250 (wave 2f): the topbar links the modules name in their settings (group topbarLinks) are palette actions for every user
        if (_definitions is not null)
        {
            var language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? "fa" : "en";
            foreach (var link in await PEMS.Application.Definitions.ModuleSettings.ListAsync(_definitions, PEMS.Application.Definitions.ModuleSettings.TopbarLinks))
                list.Add(new CommandPaletteItem(PEMS.Application.Definitions.ModuleSettings.Text(link["title"], language), null, link["url"]!.GetValue<string>(), link["icon"]!.GetValue<string>()));
        }

        var back = !string.IsNullOrEmpty(returnUrl) && url.IsLocalUrl(returnUrl) ? returnUrl : "/";
        foreach (var (theme, icon, key) in new[] { ("light", "bi-sun", "Theme_Light"), ("dark", "bi-moon-stars", "Theme_Dark"), ("turquoise", "bi-gem", "Theme_Turquoise") })
            if (theme != currentTheme)
                list.Add(new CommandPaletteItem(_text["Palette_Action_Theme", _text[key]], null,
                    url.Action("SetTheme", "Theme", new { area = "", theme, returnUrl = back })!, icon));

        var fa = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
        list.Add(new CommandPaletteItem(_text["Palette_Action_Language", fa ? "English" : "فارسی"], null,
            url.Action("SetCulture", "Culture", new { area = "", culture = fa ? "en" : "fa", returnUrl = back })!, "bi-translate"));
        return list;
    }

    public string GroupTitle(string entityType)
    {
        var text = _text["Palette_Group_" + entityType];
        return text.ResourceNotFound ? entityType : text.Value;
    }

    public static string ThemeOf(HttpRequest request) => ThemeController.Normalize(request.Cookies[ThemeController.CookieName]);
}
