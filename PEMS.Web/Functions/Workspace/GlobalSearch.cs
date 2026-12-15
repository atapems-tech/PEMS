using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using PEMS.Application.Interfaces;
using PEMS.Web.Navigation;

namespace PEMS.Web.Functions.Workspace;

/// <summary>One result of the global search: the type it belongs to, its label, a short second line and the page of the record.</summary>
public sealed record GlobalSearchRow(string Type, string Label, string Sub, string Url);

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module workspace: the operations of the area GlobalSearch, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-703: the results of the global search page. It asks <see cref="CommandPaletteService"/> (permission and row scope of SCRUM-64) and never reads a table itself.
/// Contract: The full results page of the top-bar search as rows (SCRUM-703): only what the command palette shows, with the same permission and row-scope checks.
/// </summary>
public sealed class GlobalSearchFunctions(CommandPaletteService palette, IHttpContextAccessor http, IUrlHelperFactory urls)
{
    public const int MinLength = 2;
    public const int PerType = 15;

    [PEMS.Application.Common.PemsOperation("GlobalSearch", "Search")]
    public async Task<List<GlobalSearchRow>> SearchAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < MinLength) return [];
        var context = http.HttpContext ?? throw new InvalidOperationException("The search needs the request it runs in.");
        var url = urls.GetUrlHelper(new ActionContext(context, context.GetRouteData(), new ActionDescriptor()));
        var groups = await palette.SearchAsync(query, url, PerType);
        return groups.SelectMany(g => g.Items.Select(i => new GlobalSearchRow(g.Title, i.Label, i.Sub ?? "", i.Url))).ToList();
    }
}
