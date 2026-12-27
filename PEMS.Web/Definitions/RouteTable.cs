using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing.Template;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// One route table in the definition store maps a URL pattern to a generic host (page, form or data source) with the captured values, so no per-entity
// controller is needed and an old link keeps working after its controller is deleted. The table is only asked when no controller or hub answered the request,
// so a definition can never shadow a code route; it fills the place a deleted controller leaves.

/// <summary>A route definition: <c>{ "pattern": "WorkOrder/Details/{id}", "target": "/p/work-order-details?id={id}", "permanent": false }</c>.</summary>
public sealed class RouteDefinitionKind : IDefinitionKind
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("route");
    private static readonly CatalogInputs ListAllowed = CatalogInputs.Of("routes");
    // /a/ for an action a GET may run (an inline download, an export by link)
    public static readonly string[] HostPrefixes = ["/p/", "/f/", "/d/", "/x/", "/a/", "/Files/Download/"];
    private static readonly Regex Placeholder = new(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

    private static readonly Regex SlugAddress =
        new(@"^/[a-z](?:[a-z0-9]|-(?=[a-z0-9]))*(?:/(?:\{[A-Za-z_][A-Za-z0-9_]*\}|[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9]))*))+$", RegexOptions.Compiled);

    private static readonly Regex OldAddress = new(@"^(?:/(?:[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9]))*|\{[A-Za-z_][A-Za-z0-9_]*\}))+$",
        RegexOptions.Compiled);

    /// <summary>True when <paramref name="target"/> is an old address of this site (see <see cref="OldAddress"/>) whose first segment is not a reserved
    /// prefix.</summary>
    public static bool IsOldAddress(string target)
        => OldAddress.IsMatch(target) && target.Split('/',
            3)[1].ToLowerInvariant() is not ("api" or "hubs" or "p" or "f" or "a" or "d" or "x" or "files" or "lib" or "css" or "js" or "_framework");

    private static readonly Regex QueryName = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);

    /// <summary>True when <paramref name="target"/> is a slug address whose first segment is not a reserved prefix (a host, the API, the files).</summary>
    public static bool IsSlugAddress(string target)
        => SlugAddress.IsMatch(target)
            && target.Split('/', 3)[1] is not ("api" or "hubs" or "p" or "f" or "a" or "d" or "x" or "files" or "lib" or "css" or "js");

    public static IReadOnlyList<string> FromQuery(JsonObject row)
        => row["fromQuery"] is JsonArray list ? list.Select(Str).OfType<string>().Where(q => QueryName.IsMatch(q)).Distinct(StringComparer.Ordinal).ToList()
            : [];

    public string Key => "route";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A route is an object.")];
        if (root.ContainsKey("routes"))
        {
            errors.ExpectOnly(root, ListAllowed, "", "a property of a route list");
            if (root["routes"] is not JsonArray rows || rows.Count == 0)
                { errors.WrongType("/routes", "routes is a list of at least one route."); return errors; }
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i] is not JsonObject row) { errors.WrongType($"/routes/{i}", "A route is an object."); continue; }
                ValidateRow(row, $"/routes/{i}", errors);
            }
            return errors;
        }
        ValidateRow(root, "", errors);
        return errors;
    }

    private static void ValidateRow(JsonObject root, string at, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(root, Allowed, at, "a property of a route");

        var pattern = Str(root["pattern"]);
        var target = Str(root["target"]);
        if (string.IsNullOrWhiteSpace(pattern)) errors.Required(at + "/pattern", "A route needs a pattern.");
        else
        {
            var bad = PatternProblem(pattern, hostAddress: true);
            if (bad is not null) errors.Add(new(at + "/pattern", "invalid-pattern", "Def_Err_Pattern", bad));
        }
        var oldAddress = On(root["oldAddress"]);
        errors.Expect(root["oldAddress"], IsYesNo, at + "/oldAddress", "oldAddress is true or false.");
        if (string.IsNullOrWhiteSpace(target)) errors.Required(at + "/target", "A route needs a target.");
        else if (oldAddress ? !IsOldAddress(target) : !HostPrefixes.Any(h => target.StartsWith(h, StringComparison.Ordinal))
            && !IsSlugAddress(target.Split('?', 2)[0]))
            errors.Add(new(at + "/target", "invalid-target", "Def_Err_Target", oldAddress
                ? "With oldAddress the target is another old address of this site: /Name/... with letters, digits, hyphens and placeholders, no reserved "
                    + "prefix and no query."
                : "The target must start with /p/, /f/ or /d/ (a generic host), or be the slug address of a model or module screen (/module/model...)."));
        else if (!string.IsNullOrWhiteSpace(pattern) && PatternProblem(pattern, hostAddress: true) is null)
        {
            var names = Parameters(pattern);
            names.UnionWith(FromQuery(root));
            foreach (Match m in Placeholder.Matches(target))
                if (!names.Contains(m.Groups[1].Value))
                    errors.Add(new(at + "/target", "unknown-placeholder", "Def_Err_Placeholder",
                        $"'{{{m.Groups[1].Value}}}' is not a parameter of the pattern."));
        }
        errors.Expect(root["permanent"], IsYesNo, at + "/permanent", "permanent is true or false.");
        errors.Expect(root["filters"], IsYesNo, at + "/filters", "filters is true or false.");
        if (root["fromQuery"] is { } fq && (fq is not JsonArray fql || fql.Count == 0 || fql.Any(n => Str(n) is not { } q || !QueryName.IsMatch(q))))
            errors.WrongType(at + "/fromQuery", "fromQuery is a list of query parameter names.");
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

    /// <summary>Why a pattern is refused; null when it is a plain relative route template.</summary>
    internal static string? PatternProblem(string pattern, bool hostAddress = false)
    {
        if (pattern.StartsWith('/') || pattern.StartsWith('~')) return "The pattern is relative: no leading slash.";
        if (pattern.Contains("//") || pattern.Contains("..") || pattern.Contains('?') || pattern.Contains('#'))
            return "The pattern may not contain '//', '..', '?' or '#'.";
        var first = pattern.Split('/', 2)[0].ToLowerInvariant();
        if (hostAddress && first is "p" or "f" && OldHostAddress.IsMatch(pattern)) first = "";
        if (first is "api" or "hubs" or "p" or "f" or "a" or "d" or "files" or "lib" or "css" or "js" or "_framework")
            return $"'{first}' is a reserved prefix.";
        try { TemplateParser.Parse(pattern);
            } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return "Not a valid route template: " + ex.Message; }
        return null;
    }

    private static readonly Regex OldHostAddress = new(@"^(?:p/[a-z0-9][a-z0-9._-]*|f/[a-z0-9][a-z0-9._-]*(?:/\{[A-Za-z_][A-Za-z0-9_]*\})?)$",
        RegexOptions.Compiled);

    internal static HashSet<string> Parameters(string pattern)
        => TemplateParser.Parse(pattern).Parameters.Select(p => p.Name!).ToHashSet(StringComparer.Ordinal);
}

public sealed record RouteMatch(string Location, bool Permanent);

/// <summary>The compiled table: matches a request path and builds the target location.</summary>
public sealed class RouteTable(IDefinitionStore store, IConfiguration? settings = null, TimeProvider? clock = null)
{
    /// <summary>The setting with the last day (<c>yyyy-MM-dd</c>) the old addresses answer: the rows of <see cref="OldAddressRows"/> and the naming rule. Empty
    /// = no end.</summary>
    public const string OldAddressesUntil = "Routes:OldAddressesUntil";
    private const string OldAddressRows = "legacy-redirects";

    /// <summary>The last day of the old addresses; a value that is no date stops the start (<see cref="RouteTableExtensions.UseRouteTable"/>).</summary>
    public static DateOnly? LastDay(IConfiguration? settings)
        => settings?[OldAddressesUntil] is not { Length: > 0 } day ? null
            : DateOnly.TryParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var last)
                ? last : throw new InvalidOperationException($"{OldAddressesUntil} is a date, yyyy-MM-dd.");

    private sealed record Entry(string Pattern, TemplateMatcher Matcher, string Target, bool Permanent, string Key, IReadOnlyList<string> FromQuery,
        bool Filters);
    private sealed record Compiled(string Signature, IReadOnlyList<Entry> Entries, RouteConvention Convention);
    private volatile Compiled _compiled = new("", [], RouteConvention.Empty);

    /// <summary>The location an old address moved to, or null.</summary>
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
                    .SelectMany(q => q.Value.Select(v => new KeyValuePair<string, string?>(e.Filters && !q.Key.StartsWith("f.", StringComparison.Ordinal)
                        ? "f." + q.Key : q.Key, v))).ToList();
                carried = rest.Count == 0 ? null : Microsoft.AspNetCore.Http.QueryString.Create(rest).Value;
            }
            var target = Regex.Replace(e.Target, @"\{([A-Za-z_][A-Za-z0-9_]*)\}", m => segments.TryGetValue(m.Groups[1].Value, out var v)
                ? Uri.EscapeDataString(v?.ToString() ?? "") : "");
            return new RouteMatch(WithQuery(target, carried), e.Permanent);
        }
        // no row matched, so the naming rule may still know the address
        if (!convention) return null;
        return table.Convention.Resolve(trimmed) is { } derived ? new RouteMatch(WithQuery(derived, queryString), false) : null;
    }

    /// <summary>A row of the compiled table: its pattern, declared target, whether it is permanent, the definition it came from, the query parameters it reads,
    /// and a request it matches.</summary>
    public sealed record Row(string Pattern, string Target, bool Permanent, string Key, IReadOnlyList<string> FromQuery, string SamplePath,
        string? SampleQuery);

    /// <summary>The rows of the table in the order <see cref="MatchAsync"/> tries them, each with a sample request built from its parsed template (every
    /// parameter <c>1</c>, a catch-all empty, the <c>fromQuery</c> parameters <c>1</c>), so whoever lists the old addresses asks the table itself where each
    /// goes (an earlier row may win).</summary>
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
        var ended = LastDay(settings) is { } last && DateOnly.FromDateTime((clock ?? TimeProvider.System).GetLocalNow().DateTime) > last;
        if (ended) routes = routes.Where(r => r.Key != OldAddressRows).ToList();
        var signature = Signature(routes, pages, forms) + (ended ? "-ended" : "");
        var current = _compiled;
        if (current.Signature == signature) return current;

        var entries = new List<Entry>();
        foreach (var r in routes)
        {
            if (JsonNode.Parse(r.PayloadJson) is not JsonObject root) continue;
            foreach (var o in RouteDefinitionKind.Rows(root))   // a single route, or the rows of a route list in their order
            {
                if (Str(o["pattern"]) is not { } pattern || Str(o["target"]) is not { } target) continue;
                if (RouteDefinitionKind.PatternProblem(pattern, hostAddress: true) is not null) continue;
                entries.Add(new Entry(pattern, new TemplateMatcher(TemplateParser.Parse(pattern), new RouteValueDictionary()), target,
                    On(o["permanent"]), r.Key,
                    RouteDefinitionKind.FromQuery(o), On(o["filters"])));
            }
        }
        // a page may declare its own public route: /{route} shows /p/{key}
        foreach (var p in pages)
        {
            if (JsonNode.Parse(p.PayloadJson) is not JsonObject o || Str(o["route"]) is not { } rv) continue;
            var pattern = rv.Trim('/');
            // A row of a route definition wins over a page's route of the same pattern in any case (the template matcher ignores case), as the endpoint it
            // replaced did
            if (pattern.Length == 0 || RouteDefinitionKind.PatternProblem(pattern) is not null
                || entries.Any(e => string.Equals(e.Pattern, pattern, StringComparison.OrdinalIgnoreCase))) continue;
            entries.Add(new Entry(pattern, new TemplateMatcher(TemplateParser.Parse(pattern), new RouteValueDictionary()), "/p/" + p.Key, false, p.Key, [],
                false));
        }
        // OrderBy is stable, so the rows of one route list keep their order
        var compiled = new Compiled(signature, entries.OrderBy(e => e.Pattern.Contains('{') ? 1 : 0).ThenBy(e => e.Key, StringComparer.Ordinal).ToList(),
            ended ? RouteConvention.Empty : new RouteConvention(pages.Select(p => p.Key), forms.Select(f => f.Key)));
        _compiled = compiled;
        return compiled;
    }

    private static string Signature(IReadOnlyList<PublishedDefinition> routes, IReadOnlyList<PublishedDefinition> pages,
        IReadOnlyList<PublishedDefinition> forms)
    {
        var sb = new StringBuilder();
        foreach (var d in routes.OrderBy(d => d.Key, StringComparer.Ordinal)) sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        sb.Append('|');
        foreach (var d in pages.Where(d => d.PayloadJson.Contains("\"route\"", StringComparison.Ordinal)).OrderBy(d => d.Key, StringComparer.Ordinal))
            sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        // the naming rule reads only the names of the pages and forms
        sb.Append('|');
        foreach (var k in pages.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal)) sb.Append(k).Append(';');
        sb.Append('|');
        foreach (var k in forms.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal)) sb.Append(k).Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
