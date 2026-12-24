using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-768 (the sprint goal: a screen is data). One route table in the definition store maps a URL pattern to a generic host (page, form or data source) with the captured values, so no
// per-entity controller is needed and an old link keeps working after its controller is deleted. The table is only asked when no controller or hub answered the request, so a definition can never
// shadow a code route; it fills the place a deleted controller leaves. A page may also declare its own public route (the `route` of a page definition).
// SCRUM-1231: old addresses that follow the naming rule (Name, Name/Index, Name/Details/{id}, Name/Create, Name/Edit/{id}, with an optional area such as Admin/) need no definition:
// RouteConvention works them out from the published page and form names. Only the irregular ones are data, as rows of one route definition ({ "routes": [ ... ] }).

/// <summary>
/// A route definition: <c>{ "pattern": "WorkOrder/Details/{id}", "target": "/p/work-order-details?id={id}", "permanent": false }</c>. The pattern is an ASP.NET route template (no leading slash);
/// the target is a path of a generic host (<c>/p/</c>, <c>/f/</c>, <c>/d/</c>) whose <c>{name}</c> placeholders are the captured values; the query string of the request is carried over.
/// SCRUM-1231: a route definition may instead hold a list of such rows, <c>{ "routes": [ { "pattern", "target", "permanent" } ] }</c>, each validated alone; the single shape stays valid.
/// SCRUM-1270 (design §4, one legacy redirect table): a target may also be the slug address of a model or module screen (<c>/survey/campaign/{id}</c>); a row may name <c>fromQuery</c>, query
/// parameters that fill placeholders the pattern has not (<c>p/survey-campaign-details</c> with <c>?id=7</c> to <c>/survey/campaign/7</c>); and a pattern may be the old address of a page or form
/// (<c>p/key</c>, <c>f/key</c>, <c>f/key/{id}</c>), asked by the page and form hosts only when that page or form no longer exists, so a row can never shadow a published one.
/// SCRUM-1250 (N7): a row with <c>"oldAddress": true</c> sends to another old address of this site (<c>/Warehouse/Inventory/{action}</c>: a path of letters, digits and hyphens with placeholders,
/// no reserved prefix), which the table or the naming rule resolves again; such a target names no definition.
/// SCRUM-1385: a row with <c>"filters": true</c> hands the query of the request on as filters of a list (<c>?status=Open</c> becomes <c>?f.status=Open</c>), for the old address of a list or an export.
/// </summary>
public sealed class RouteDefinitionKind : IDefinitionKind
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("route");
    private static readonly CatalogInputs ListAllowed = CatalogInputs.Of("routes");
    public static readonly string[] HostPrefixes = ["/p/", "/f/", "/d/", "/x/", "/a/", "/Files/Download/"];   // SCRUM-1250: /a/ for an action a GET may run (an inline download, an export by link)
    private static readonly Regex Placeholder = new(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

    /// <summary>SCRUM-1270: the slug address of a model or module screen, <c>/m/x</c>, <c>/m/x/new</c>, <c>/m/x/{id}</c>, <c>/m/x/{id}/edit</c>, <c>/m/s</c> (slugs or placeholders after the module).</summary>
    private static readonly Regex SlugAddress = new(@"^/[a-z](?:[a-z0-9]|-(?=[a-z0-9]))*(?:/(?:\{[A-Za-z_][A-Za-z0-9_]*\}|[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9]))*))+$", RegexOptions.Compiled);

    /// <summary>SCRUM-1250: an old address of this site as the target of a row with <c>oldAddress</c>: segments of letters, digits and hyphens, or placeholders.</summary>
    private static readonly Regex OldAddress = new(@"^(?:/(?:[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9]))*|\{[A-Za-z_][A-Za-z0-9_]*\}))+$", RegexOptions.Compiled);

    /// <summary>SCRUM-1250: true when <paramref name="target"/> is an old address of this site (see <see cref="OldAddress"/>) whose first segment is not a reserved prefix.</summary>
    public static bool IsOldAddress(string target)
        => OldAddress.IsMatch(target) && target.Split('/', 3)[1].ToLowerInvariant() is not ("api" or "hubs" or "p" or "f" or "a" or "d" or "x" or "files" or "lib" or "css" or "js" or "_framework");

    /// <summary>SCRUM-1270: a query parameter a row may read (<c>fromQuery</c>).</summary>
    private static readonly Regex QueryName = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);

    /// <summary>SCRUM-1270: true when <paramref name="target"/> is a slug address whose first segment is not a reserved prefix (a host, the API, the files).</summary>
    public static bool IsSlugAddress(string target)
        => SlugAddress.IsMatch(target) && target.Split('/', 3)[1] is not ("api" or "hubs" or "p" or "f" or "a" or "d" or "x" or "files" or "lib" or "css" or "js");

    /// <summary>SCRUM-1270: the query parameters a row fills placeholders from.</summary>
    public static IReadOnlyList<string> FromQuery(JsonObject row)
        => row["fromQuery"] is JsonArray list ? list.Select(Str).OfType<string>().Where(q => QueryName.IsMatch(q)).Distinct(StringComparer.Ordinal).ToList() : [];

    public string Key => "route";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A route is an object.")];
        if (root.ContainsKey("routes"))
        {
            foreach (var p in root) if (!ListAllowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a route list."));
            if (root["routes"] is not JsonArray rows || rows.Count == 0) { errors.Add(new("/routes", "wrong-type", "Def_Err_Type", "routes is a list of at least one route.")); return errors; }
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i] is not JsonObject row) { errors.Add(new($"/routes/{i}", "wrong-type", "Def_Err_Type", "A route is an object.")); continue; }
                ValidateRow(row, $"/routes/{i}", errors);
            }
            return errors;
        }
        ValidateRow(root, "", errors);
        return errors;
    }

    private static void ValidateRow(JsonObject root, string at, List<DefinitionFieldError> errors)
    {
        foreach (var p in root) if (!Allowed.Contains(p.Key)) errors.Add(new(at + "/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a route."));

        var pattern = Str(root["pattern"]);
        var target = Str(root["target"]);
        if (string.IsNullOrWhiteSpace(pattern)) errors.Add(new(at + "/pattern", "required", "Def_Err_Required", "A route needs a pattern."));
        else
        {
            var bad = PatternProblem(pattern, hostAddress: true);
            if (bad is not null) errors.Add(new(at + "/pattern", "invalid-pattern", "Def_Err_Pattern", bad));
        }
        var oldAddress = root["oldAddress"] is JsonValue ov && ov.GetValueKind() == JsonValueKind.True;
        if (root["oldAddress"] is { } oa && !(oa is JsonValue oav && oav.GetValueKind() is JsonValueKind.True or JsonValueKind.False)) errors.Add(new(at + "/oldAddress", "wrong-type", "Def_Err_Type", "oldAddress is true or false."));
        if (string.IsNullOrWhiteSpace(target)) errors.Add(new(at + "/target", "required", "Def_Err_Required", "A route needs a target."));
        else if (oldAddress ? !IsOldAddress(target) : !HostPrefixes.Any(h => target.StartsWith(h, StringComparison.Ordinal)) && !IsSlugAddress(target.Split('?', 2)[0]))
            errors.Add(new(at + "/target", "invalid-target", "Def_Err_Target", oldAddress
                ? "With oldAddress the target is another old address of this site: /Name/... with letters, digits, hyphens and placeholders, no reserved prefix and no query."
                : "The target must start with /p/, /f/ or /d/ (a generic host), or be the slug address of a model or module screen (/module/model...)."));
        else if (!string.IsNullOrWhiteSpace(pattern) && PatternProblem(pattern, hostAddress: true) is null)
        {
            var names = Parameters(pattern);
            names.UnionWith(FromQuery(root));   // SCRUM-1270
            foreach (Match m in Placeholder.Matches(target))
                if (!names.Contains(m.Groups[1].Value)) errors.Add(new(at + "/target", "unknown-placeholder", "Def_Err_Placeholder", $"'{{{m.Groups[1].Value}}}' is not a parameter of the pattern."));
        }
        if (root["permanent"] is { } perm && !(perm is JsonValue pv && pv.GetValueKind() is JsonValueKind.True or JsonValueKind.False)) errors.Add(new(at + "/permanent", "wrong-type", "Def_Err_Type", "permanent is true or false."));
        if (root["filters"] is { } filters && !(filters is JsonValue fiv && fiv.GetValueKind() is JsonValueKind.True or JsonValueKind.False)) errors.Add(new(at + "/filters", "wrong-type", "Def_Err_Type", "filters is true or false."));
        if (root["fromQuery"] is { } fq && (fq is not JsonArray fql || fql.Count == 0 || fql.Any(n => Str(n) is not { } q || !QueryName.IsMatch(q))))
            errors.Add(new(at + "/fromQuery", "wrong-type", "Def_Err_Type", "fromQuery is a list of query parameter names."));
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [];
        var refs = new List<DefinitionRef>();
        foreach (var row in Rows(root))
        {
            if (Str(row["target"]) is not { } target) continue;
            var m = Regex.Match(target, "^/(p|f|d)/([a-z0-9][a-z0-9._-]*)");
            if (!m.Success) continue;
            var kind = m.Groups[1].Value switch { "p" => "page", "f" => "form", _ => "data-source" };
            var r = new DefinitionRef(kind, m.Groups[2].Value, "routes-to");
            if (!refs.Contains(r)) refs.Add(r);
        }
        return refs;
    }

    /// <summary>The rows of a route definition: the list of <c>routes</c>, or the definition itself when it is a single route.</summary>
    public static IEnumerable<JsonObject> Rows(JsonObject root)
        => root["routes"] is JsonArray rows ? rows.OfType<JsonObject>() : new[] { root };

    /// <summary>
    /// Why a pattern is refused; null when it is a plain relative route template. SCRUM-1270: with <paramref name="hostAddress"/> (a row of the route table) the old address of a page or form
    /// (<c>p/key</c>, <c>f/key</c>, <c>f/key/{id}</c>) is allowed too.
    /// </summary>
    internal static string? PatternProblem(string pattern, bool hostAddress = false)
    {
        if (pattern.StartsWith('/') || pattern.StartsWith('~')) return "The pattern is relative: no leading slash.";
        if (pattern.Contains("//") || pattern.Contains("..") || pattern.Contains('?') || pattern.Contains('#')) return "The pattern may not contain '//', '..', '?' or '#'.";
        var first = pattern.Split('/', 2)[0].ToLowerInvariant();
        if (hostAddress && first is "p" or "f" && OldHostAddress.IsMatch(pattern)) first = "";
        if (first is "api" or "hubs" or "p" or "f" or "a" or "d" or "files" or "lib" or "css" or "js" or "_framework") return $"'{first}' is a reserved prefix.";
        try { TemplateParser.Parse(pattern); } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return "Not a valid route template: " + ex.Message; }
        return null;
    }

    /// <summary>SCRUM-1270: the old address of a page or form: <c>p/key</c>, <c>f/key</c> or <c>f/key/{id}</c>.</summary>
    private static readonly Regex OldHostAddress = new(@"^(?:p/[a-z0-9][a-z0-9._-]*|f/[a-z0-9][a-z0-9._-]*(?:/\{[A-Za-z_][A-Za-z0-9_]*\})?)$", RegexOptions.Compiled);

    internal static HashSet<string> Parameters(string pattern)
        => TemplateParser.Parse(pattern).Parameters.Select(p => p.Name!).ToHashSet(StringComparer.Ordinal);

    private static string? Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
}

public sealed record RouteMatch(string Location, bool Permanent);

/// <summary>The compiled table: matches a request path and builds the target location. Rebuilt only when the published routes change (the signature of their content hashes).</summary>
public sealed class RouteTable(IDefinitionStore store)
{
    private sealed record Entry(string Pattern, TemplateMatcher Matcher, string Target, bool Permanent, string Key, IReadOnlyList<string> FromQuery, bool Filters);
    private sealed record Compiled(string Signature, IReadOnlyList<Entry> Entries, RouteConvention Convention);
    private volatile Compiled _compiled = new("", [], RouteConvention.Empty);

    /// <summary>
    /// The location an old address moved to, or null. SCRUM-1270: <paramref name="convention"/> false asks the rows only (the page and form hosts, for an address under <c>/p/</c> or <c>/f/</c>);
    /// a row with <c>fromQuery</c> matches only when the request has those parameters, which fill the placeholders and are not carried over.
    /// </summary>
    public async Task<RouteMatch?> MatchAsync(string path, string? queryString, string appKey = "core", CancellationToken ct = default, bool convention = true)
    {
        var table = await CompileAsync(appKey, ct);
        var trimmed = path.Trim('/');
        var segments = new RouteValueDictionary();
        var query = string.IsNullOrEmpty(queryString) ? null : Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(queryString);
        // exact patterns first (no parameters), then the more specific templates; the order is the key order of the definitions
        foreach (var e in table.Entries)
        {
            segments.Clear();
            if (!e.Matcher.TryMatch("/" + trimmed, segments)) continue;
            var carried = queryString;
            var names = e.FromQuery;
            if (names.Count > 0 || (e.Filters && query is not null))
            {
                if (names.Any(n => query?.TryGetValue(n, out var qv) != true || string.IsNullOrEmpty(qv.ToString()))) continue;
                foreach (var n in names) segments[n] = query![n].ToString();
                var rest = query!.Where(q => !names.Contains(q.Key, StringComparer.Ordinal))
                    .SelectMany(q => q.Value.Select(v => new KeyValuePair<string, string?>(e.Filters && !q.Key.StartsWith("f.", StringComparison.Ordinal) ? "f." + q.Key : q.Key, v))).ToList();
                carried = rest.Count == 0 ? null : Microsoft.AspNetCore.Http.QueryString.Create(rest).Value;
            }
            var target = Regex.Replace(e.Target, @"\{([A-Za-z_][A-Za-z0-9_]*)\}", m => segments.TryGetValue(m.Groups[1].Value, out var v) ? Uri.EscapeDataString(v?.ToString() ?? "") : "");
            return new RouteMatch(WithQuery(target, carried), e.Permanent);
        }
        // SCRUM-1231: no row matched, so the naming rule may still know the address
        if (!convention) return null;
        return table.Convention.Resolve(trimmed) is { } derived ? new RouteMatch(WithQuery(derived, queryString), false) : null;
    }

    /// <summary>SCRUM-1283: a row of the compiled table: its pattern, declared target, whether it is permanent, the definition it came from, the query parameters it reads, and a request it matches.</summary>
    public sealed record Row(string Pattern, string Target, bool Permanent, string Key, IReadOnlyList<string> FromQuery, string SamplePath, string? SampleQuery);

    /// <summary>
    /// SCRUM-1283: the rows of the table in the order <see cref="MatchAsync"/> tries them, each with a sample request built from its parsed template (every parameter <c>1</c>, a catch-all empty,
    /// the <c>fromQuery</c> parameters <c>1</c>), so whoever lists the old addresses asks the table itself where each goes (an earlier row may win).
    /// </summary>
    public async Task<IReadOnlyList<Row>> RowsAsync(string appKey = "core", CancellationToken ct = default)
        => (await CompileAsync(appKey, ct)).Entries.Select(e => new Row(e.Pattern, e.Target, e.Permanent, e.Key, e.FromQuery, Sample(e.Pattern),
            e.FromQuery is { Count: > 0 } names ? "?" + string.Join('&', names.Select(n => n + "=1")) : null)).ToList();

    private static string Sample(string pattern)
    {
        var segments = TemplateParser.Parse(pattern).Segments
            .Select(segment => string.Concat(segment.Parts.Select(part => part.IsLiteral ? part.Text : part.IsCatchAll ? "" : "1")))
            .Where(text => text.Length > 0);
        return "/" + string.Join('/', segments);
    }

    private static string WithQuery(string target, string? queryString)
        => string.IsNullOrEmpty(queryString) || queryString == "?" ? target : target + (target.Contains('?') ? "&" : "?") + queryString.TrimStart('?');

    private async Task<Compiled> CompileAsync(string appKey, CancellationToken ct)
    {
        var routes = await store.ListPublishedAsync("route", appKey, ct);
        var pages = await store.ListPublishedAsync("page", appKey, ct);
        var forms = await store.ListPublishedAsync("form", appKey, ct);
        var signature = Signature(routes, pages, forms);
        var current = _compiled;
        if (current.Signature == signature) return current;

        var entries = new List<Entry>();
        foreach (var r in routes)
        {
            if (JsonNode.Parse(r.PayloadJson) is not JsonObject root) continue;
            foreach (var o in RouteDefinitionKind.Rows(root))   // a single route, or the rows of a route list in their order
            {
                if (o["pattern"] is not JsonValue pj || pj.GetValueKind() != JsonValueKind.String || o["target"] is not JsonValue tj || tj.GetValueKind() != JsonValueKind.String) continue;
                var pattern = (string)pj!; var target = (string)tj!;
                if (RouteDefinitionKind.PatternProblem(pattern, hostAddress: true) is not null) continue;
                entries.Add(new Entry(pattern, new TemplateMatcher(TemplateParser.Parse(pattern), new RouteValueDictionary()), target, o["permanent"] is JsonValue pv && pv.GetValueKind() == JsonValueKind.True, r.Key,
                    RouteDefinitionKind.FromQuery(o), o["filters"] is JsonValue fv && fv.GetValueKind() == JsonValueKind.True));
            }
        }
        // a page may declare its own public route: /{route} shows /p/{key}
        foreach (var p in pages)
        {
            if (JsonNode.Parse(p.PayloadJson) is not JsonObject o || o["route"] is not JsonValue rv || rv.GetValueKind() != JsonValueKind.String) continue;
            var pattern = ((string)rv!).Trim('/');
            // SCRUM-1250: a row of a route definition wins over a page's route of the same pattern in any case (the template matcher ignores case), as the endpoint it replaced did
            if (pattern.Length == 0 || RouteDefinitionKind.PatternProblem(pattern) is not null || entries.Any(e => string.Equals(e.Pattern, pattern, StringComparison.OrdinalIgnoreCase))) continue;
            entries.Add(new Entry(pattern, new TemplateMatcher(TemplateParser.Parse(pattern), new RouteValueDictionary()), "/p/" + p.Key, false, p.Key, [], false));
        }
        // OrderBy is stable, so the rows of one route list keep their order
        var compiled = new Compiled(signature, entries.OrderBy(e => e.Pattern.Contains('{') ? 1 : 0).ThenBy(e => e.Key, StringComparer.Ordinal).ToList(),
            new RouteConvention(pages.Select(p => p.Key), forms.Select(f => f.Key)));
        _compiled = compiled;
        return compiled;
    }

    private static string Signature(IReadOnlyList<PublishedDefinition> routes, IReadOnlyList<PublishedDefinition> pages, IReadOnlyList<PublishedDefinition> forms)
    {
        var sb = new StringBuilder();
        foreach (var d in routes.OrderBy(d => d.Key, StringComparer.Ordinal)) sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        sb.Append('|');
        foreach (var d in pages.Where(d => d.PayloadJson.Contains("\"route\"", StringComparison.Ordinal)).OrderBy(d => d.Key, StringComparer.Ordinal)) sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        // the naming rule reads only the names of the pages and forms
        sb.Append('|');
        foreach (var k in pages.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal)) sb.Append(k).Append(';');
        sb.Append('|');
        foreach (var k in forms.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal)) sb.Append(k).Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}

/// <summary>
/// SCRUM-1231: the naming rule for old addresses. A name is compared without case and hyphens (<c>WorkOrder</c> = <c>work-order</c>), with an optional area segment before it (<c>Admin/Users</c>):
/// <c>Name</c>, <c>Name/Index</c> → the list page <c>/p/name</c> (or its plural -s, -es, -ies); <c>Name/Details/{id}</c> → <c>/p/name-details?id={id}</c>;
/// <c>Name/Create</c> → the form <c>/f/name-create</c>, else <c>/f/name</c>; <c>Name/Edit/{id}</c> → <c>/f/name-edit/{id}</c>, else <c>/f/name/{id}</c>; any deeper unknown address → the list page of the
/// area's name, then of the first name. A target is used only when that page or form is published, so a removed screen simply stops matching. Rows of the route table always win.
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
        if (action == "details" && rest == 2 && _pages.TryGetValue(n + "details", out var details)) return "/p/" + details + "?id=" + Uri.EscapeDataString(segs[i + 2]);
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
    /// Asks the route table for every GET (SCRUM-1250: and HEAD) that no endpoint answered; a match redirects to the generic host. Place it after routing and authentication, before the endpoints.
    /// </summary>
    public static IApplicationBuilder UseRouteTable(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.GetEndpoint() is null && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) && context.Request.Path.HasValue && context.Request.Path.Value != "/")
        {
            var table = context.RequestServices.GetRequiredService<RouteTable>();
            var match = await table.MatchAsync(context.Request.Path.Value!, context.Request.QueryString.Value, ct: context.RequestAborted);
            if (match is not null)
            {
                context.Response.Redirect(match.Location, match.Permanent);
                return;
            }
        }
        await next();
    });

    /// <summary>
    /// SCRUM-1270: the page and form hosts ask this when their definition does not exist: a row of the route table for the old address (<c>p/key</c>, <c>f/key/{id}</c>) redirects to where the
    /// screen moved (a model's slug address); null when no row knows it (the host answers not found). GET only; the naming rule is not asked.
    /// </summary>
    public static async Task<Microsoft.AspNetCore.Mvc.IActionResult?> MovedAsync(Microsoft.AspNetCore.Mvc.ControllerBase controller, CancellationToken ct)
    {
        var context = controller.HttpContext;
        if (context is null || !HttpMethods.IsGet(context.Request.Method) || context.RequestServices?.GetService<RouteTable>() is not { } table || !context.Request.Path.HasValue) return null;
        var match = await table.MatchAsync(context.Request.Path.Value!, context.Request.QueryString.Value, ct: ct, convention: false);
        if (match is null) return null;
        return match.Permanent ? controller.RedirectPermanent(match.Location) : controller.Redirect(match.Location);
    }
}
