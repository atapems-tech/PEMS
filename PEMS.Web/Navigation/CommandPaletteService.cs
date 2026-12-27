using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;

namespace PEMS.Web.Navigation;

/// <summary>A palette entry as the browser receives it (records and actions share it).</summary>
public sealed record CommandPaletteItem(string Label, string? Sub, string Url, string Icon);

/// <summary>Results of one entity type.</summary>
public sealed record CommandPaletteGroup(string Type, string Title, string Icon, int Total, IReadOnlyList<CommandPaletteItem> Items);

/// <summary>
/// SCRUM-64: builds what the command palette and the search page show. Records come from <see cref="IGlobalSearchService.SearchEverywhereAsync"/> (only
/// types the user may open, each with its row scope), with the title and icon of their definition. Actions are data (SCRUM-1087): the <c>palette</c> of the
/// models and the <c>paletteActions</c> and <c>topbarLinks</c> of the module settings, each shown to a holder of its permission, so the palette never
/// offers a page that would answer "access denied"; the switches of theme and language are the platform's own.
/// </summary>
public sealed class CommandPaletteService(IGlobalSearchService search, IStringLocalizer<SharedResource> text, IDefinitionStore? definitions = null,
    IHttpContextAccessor? http = null)
{
    private const string RecordIcon = "bi-search";

    private static bool Persian => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";

    /// <summary>A local address under the path the application is served at.</summary>
    private string Local(string? address) => http?.HttpContext?.Request.PathBase.Value + address;

    public async Task<IReadOnlyList<CommandPaletteGroup>> SearchAsync(string? query, int perType = 5, CancellationToken ct = default)
        => (await search.SearchEverywhereAsync(query ?? "", perType, ct)).Select(g =>
        {
            var icon = g.Icon ?? RecordIcon;
            var items = g.Items.Select(x => new CommandPaletteItem(x.Label, x.SubLabel, Local(x.Url), x.Icon ?? icon)).ToList();
            return new CommandPaletteGroup(g.EntityType, g.Title ?? GroupTitle(g.EntityType), icon, g.TotalCount, items);
        }).ToList();

    public async Task<IReadOnlyList<CommandPaletteItem>> ActionsAsync(IUrlHelper url, string? returnUrl, string currentTheme)
    {
        var list = new List<CommandPaletteItem>();
        if (definitions is not null)
        {
            var language = Persian ? "fa" : "en";
            CommandPaletteItem Item(System.Text.Json.Nodes.JsonNode of)
                => new(ModuleSettings.Text(of["title"], language), null, Local(of["url"]!.GetValue<string>()), of["icon"]!.GetValue<string>());
            foreach (var action in await ModelLinks.PaletteAsync(definitions))
                if (await search.IsAllowedAsync(RuleOf(action["permission"]?.GetValue<string>()))) list.Add(Item(action));
            // SCRUM-1250 (wave 2f): for every user
            foreach (var link in await ModuleSettings.ListAsync(definitions, ModuleSettings.TopbarLinks)) list.Add(Item(link));
        }

        var back = !string.IsNullOrEmpty(returnUrl) && url.IsLocalUrl(returnUrl) ? returnUrl : "/";
        foreach (var (theme, icon, key) in new[] { ("light", "bi-sun", "Theme_Light"), ("dark", "bi-moon-stars", "Theme_Dark"),
            ("turquoise", "bi-gem", "Theme_Turquoise") })
            if (theme != currentTheme)
                list.Add(new CommandPaletteItem(text["Palette_Action_Theme", text[key]], null,
                    url.Action("SetTheme", "Theme", new { area = "", theme, returnUrl = back })!, icon));
        list.Add(new CommandPaletteItem(text["Palette_Action_Language", Persian ? "English" : "فارسی"], null,
            url.Action("SetCulture", "Culture", new { area = "", culture = Persian ? "en" : "fa", returnUrl = back })!, "bi-translate"));
        return list;
    }

    /// <summary>The permission an action names; any signed-in user when it names none.</summary>
    private static SearchAccessRule RuleOf(string? permission)
        => (permission ?? "").Split('.', 2) is { Length: 2 } parts ? SearchAccessRule.Permission(parts[0], parts[1]) : SearchAccessRule.AnyUser();

    private string GroupTitle(string entityType) => text["Palette_Group_" + entityType] is { ResourceNotFound: false } title ? title.Value : entityType;

    public static string ThemeOf(HttpRequest request) => ThemeController.Normalize(request.Cookies[ThemeController.CookieName]);
}
