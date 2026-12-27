using Microsoft.AspNetCore.Routing.Template;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the naming rule for old addresses. A name is compared without case and hyphens (<c>WorkOrder</c> = <c>work-order</c>), with an optional area segment before
/// it (<c>Admin/Users</c>): <c>Name</c>, <c>Name/Index</c> → the list page <c>/p/name</c> (or its plural -s, -es, -ies); <c>Name/Details/{id}</c> →
/// <c>/p/name-details?id={id}</c>; <c>Name/Create</c> → the form <c>/f/name-create</c>, else <c>/f/name</c>; <c>Name/Edit/{id}</c> → <c>/f/name-edit/{id}</c>,
/// else <c>/f/name/{id}</c>; any deeper unknown address → the list page of the area's name, then of the first name. A target is used only when that page or
/// form is published, so a removed screen simply stops matching. Rows of the route table always win.
/// </summary>
public sealed class RouteConvention
{
    public static readonly RouteConvention Empty = new([], []);
    private readonly Dictionary<string, string> _pages;
    private readonly Dictionary<string, string> _forms;

    public RouteConvention(IEnumerable<string> pageKeys, IEnumerable<string> formKeys)
    {
        _pages = Index(pageKeys);
        _forms = Index(formKeys);
    }

    private static Dictionary<string, string> Index(IEnumerable<string> keys)
    {
        var ix = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in keys.OrderBy(k => k, StringComparer.Ordinal)) ix.TryAdd(Norm(k), k);
        return ix;
    }

    private static string Norm(string s) => s.ToLowerInvariant().Replace("-", "", StringComparison.Ordinal);

    /// <summary>The target of an old address (a path without leading slash), or null when the rule does not know it.</summary>
    public string? Resolve(string path)
    {
        var segs = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length == 0) return null;
        var r = At(segs, 0);
        if (r is null && segs.Length >= 2) r = At(segs, 1);
        if (r is null && segs.Length >= 3) r = List(Norm(segs[1]));
        if (r is null && segs.Length >= 2) r = List(Norm(segs[0]));
        return r;
    }

    private string? At(string[] segs, int i)
    {
        var n = Norm(segs[i]);
        var rest = segs.Length - i - 1;
        var action = rest > 0 ? segs[i + 1].ToLowerInvariant() : "";
        if ((action is "" or "index") && rest <= 1) return List(n);
        if (action == "details" && rest == 2 && _pages.TryGetValue(n + "details", out var details))
            return "/p/" + details + "?id=" + Uri.EscapeDataString(segs[i + 2]);
        if (action == "create" && rest == 1) return Form(n, "create") is { } create ? "/f/" + create : null;
        if (action == "edit" && rest == 2) return Form(n, "edit") is { } edit ? "/f/" + edit + "/" + Uri.EscapeDataString(segs[i + 2]) : null;
        return null;
    }

    private string? Form(string n, string mode) => _forms.TryGetValue(n + mode, out var k) || _forms.TryGetValue(n, out k) ? k : null;

    private string? List(string n)
    {
        if (n.Length == 0) return null;
        foreach (var c in n.EndsWith('y') ? new[] { n, n + "s", n + "es", n[..^1] + "ies" } : new[] { n, n + "s", n + "es" })
            if (_pages.TryGetValue(c, out var k)) return "/p/" + k;
        return null;
    }
}

public static class RouteTableExtensions
{
    /// <summary>
    /// Asks the route table for every GET (and HEAD) that no endpoint answered; a match redirects to the generic host. Place it after routing and
    /// authentication, before the endpoints.
    /// </summary>
    public static IApplicationBuilder UseRouteTable(this IApplicationBuilder app)
    {
        RouteTable.LastDay(app.ApplicationServices.GetService<IConfiguration>());   // a wrong date is told at the start, not at the first old link
        return app.Use(AskAsync);
    }

    private static async Task AskAsync(HttpContext context, RequestDelegate next)
    {
        if (context.GetEndpoint() is null && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            && context.Request.Path.HasValue && context.Request.Path.Value != "/")
        {
            var table = context.RequestServices.GetRequiredService<RouteTable>();
            var match = await table.MatchAsync(context.Request.Path.Value!, context.Request.QueryString.Value, ct: context.RequestAborted);
            if (match is not null)
            {
                context.Response.Redirect(match.Location, match.Permanent);
                return;
            }
        }
        await next(context);
    }

    /// <summary>
    /// the page and form hosts ask this when their definition does not exist: a row of the route table for the old address (<c>p/key</c>, <c>f/key/{id}</c>)
    /// redirects to where the screen moved (a model's slug address); null when no row knows it (the host answers not found). GET only; the naming rule is not
    /// asked.
    /// </summary>
    public static async Task<Microsoft.AspNetCore.Mvc.IActionResult?> MovedAsync(Microsoft.AspNetCore.Mvc.ControllerBase controller, CancellationToken ct)
    {
        var context = controller.HttpContext;
        if (context is null || !HttpMethods.IsGet(context.Request.Method) || context.RequestServices?.GetService<RouteTable>() is not { } table
            || !context.Request.Path.HasValue) return null;
        var match = await table.MatchAsync(context.Request.Path.Value!, context.Request.QueryString.Value, ct: ct, convention: false);
        if (match is null) return null;
        return match.Permanent ? controller.RedirectPermanent(match.Location) : controller.Redirect(match.Location);
    }
}
