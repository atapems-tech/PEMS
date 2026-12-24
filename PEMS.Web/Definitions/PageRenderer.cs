using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>What the page renderer produced: the page markup, the title for the request's language, and what was wrong with the definition (a problem hides the part, it never breaks the page).</summary>
public sealed record RenderedPage(string Html, string? Title, IReadOnlyList<string> Problems);

/// <summary>
/// SCRUM-1283 (E1 step 0, "nothing lost" as a test): hears what the renderer decided about each part of a page, so a test reads the decisions of the real engine instead of a copy of them.
/// Called once per part instance it meets, nested template parts included: <paramref name="hiddenBy"/> is null when the part passed its <c>visible</c> expression and its <c>permission</c>
/// (then <paramref name="options"/> are its options as rendered, the row actions the user lacks already left out), else <c>visible</c> or <c>permission</c> (then the options are the instance's own).
/// A part that passes these checks may still be hidden later by its data bindings; that depends on the rows, not on the definition or the user's rights.
/// </summary>
public interface IPagePartObserver
{
    void Part(string id, string component, JsonObject instance, JsonObject options, string? hiddenBy);
}

/// <summary>
/// The render stage of the pipeline for a page definition (ADR-0011 point 8, SCRUM-438): the page names a layout (a definition of its own); the layout's containers are written
/// around the regions; every region holds component instances that are evaluated (<c>visible</c>, ADR-0015) and rendered by the component registry with the options of the
/// definition. Nothing about the page lives in code: a changed definition is a changed page.
/// </summary>
public sealed class PageRenderer(IPemsComponentRenderer renderer, ComponentManifestCatalog catalog, IDefinitionStore store, DataSourceExecutor? data = null,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery? antiforgery = null, Microsoft.AspNetCore.Http.IHttpContextAccessor? http = null, IDefinitionAccess? access = null,
    ActionExecutor? actionExecutor = null, FormOptionsHydrator? optionLists = null)
{
    /// <summary>
    /// SCRUM-1270: a part or a row action that names a <c>permission</c> is shown only to a user who has it (the instance's <c>permission</c>; a row action's <c>permission</c> in the
    /// <c>actions</c> of a grid column). The server decides again when the action runs; without the access service (tests, a host without it) such a part or action is left out.
    /// SCRUM-1270: the question is asked of the definition the part leads to (its <c>href</c> or <c>url</c>: <c>/a/{key}</c> an action, <c>/f/{key}</c> a form, <c>/p/{key}</c> a page, a slug
    /// address the definition it maps to, <see cref="ModelAddresses"/>), with the same kind and key as the host asks it, so the grants of that definition (allow or deny) count for the button as
    /// they count for the page, the form or the action; a part whose address names no definition asks for the permission alone.
    /// </summary>
    private readonly Dictionary<string, bool> _granted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Kind, string Key)?> _targets = new(StringComparer.Ordinal);
    /// <summary>SCRUM-1283: the observer of the render running on this call path (a scope of one <see cref="RenderAsync(ResolvedDefinition, PipelineRequest, CultureInfo, IPagePartObserver?, CancellationToken)"/> call, never shared by two renders).</summary>
    private static readonly AsyncLocal<IPagePartObserver?> CurrentObserver = new();

    private async Task<bool> GrantedAsync(string permission, string? address, PipelineRequest request, CancellationToken ct)
    {
        if (access is null) return false;
        var target = await TargetAsync(address, request.AppKey, ct);
        var key = string.Join(",", request.Roles.Order(StringComparer.Ordinal)) + "|" + permission + "|" + target?.Kind + "|" + target?.Key;
        if (!_granted.TryGetValue(key, out var granted))
            _granted[key] = granted = target is { } t ? await access.CanOpenAsync(t.Kind, t.Key, permission, request.Roles, ct) : await access.CanOpenAsync(permission, request.Roles, ct);
        return granted;
    }

    private static readonly System.Text.RegularExpressions.Regex Placeholder = new(@"\{\{[^}]*\}\}|\{[^}]*\}", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>SCRUM-1270: the kind and key of the definition an address opens or runs (placeholders such as <c>{id}</c> stand for a record id); null for any other address.</summary>
    private async Task<(string Kind, string Key)?> TargetAsync(string? address, string appKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(address) || address[0] != '/' || address.StartsWith("//", StringComparison.Ordinal)) return null;
        if (_targets.TryGetValue(address, out var known)) return known;
        var path = Placeholder.Replace(address, "1");
        var cut = path.IndexOfAny(['?', '#']);
        if (cut >= 0) path = path[..cut];
        var target = Host(path);
        if (target is null && ModelAddresses.Segments(path) is { } segments
            && await ModelAddresses.RewriteAsync(segments,
                async k => await store.GetPublishedAsync(SlugKinds.Model, k, appKey, ct) is not null,
                async k => await store.GetPublishedAsync(SlugKinds.Screen, k, appKey, ct) is { } s ? (true, ModelAddresses.IsForm(s.PayloadJson)) : (false, false)) is { } host)
            target = Host(host.Split('?', 2)[0]);
        _targets[address] = target;
        return target;

        static (string Kind, string Key)? Host(string p)
        {
            var parts = p.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return null;
            var kind = parts[0] switch { "a" => "action", "f" => "form", "p" => "page", _ => null };
            return kind is null ? null : (kind, parts[1]);
        }
    }

    /// <summary>
    /// SCRUM-1270: the registered component of the same key when a customised row of it is served instead (null when the served one is the registered one, or none is registered), so a
    /// page written for the newer template binds against the row (<see cref="ComponentTemplate.Bind"/>).
    /// </summary>
    private static JsonObject? RegisteredOf(PublishedDefinition served)
        => RegisteredDefinitions.Get("component", served.Key, served.AppKey) is { } registered && registered.ContentHash != served.ContentHash
            ? JsonNode.Parse(registered.PayloadJson) as JsonObject : null;

    /// <summary>SCRUM-1270: the address a part leads to: its <c>href</c>, else its <c>url</c>.</summary>
    private static string? AddressOf(JsonObject options)
        => options["href"] is JsonValue h && h.GetValueKind() == JsonValueKind.String ? (string?)h : options["url"] is JsonValue u && u.GetValueKind() == JsonValueKind.String ? (string?)u : null;

    /// <summary>SCRUM-1270: the row actions of the grid columns (<c>columns[].actions[]</c>), and (SCRUM-1385) the actions in the head of a record (<c>hero.actions[]</c>), whose <c>permission</c> the user lacks are left out.</summary>
    private async Task KeepPermittedActionsAsync(JsonObject options, PipelineRequest request, CancellationToken ct)
    {
        foreach (var holder in (options["columns"] as JsonArray ?? []).Append(options["hero"]).OfType<JsonObject>())
        {
            if (holder["actions"] is not JsonArray actions) continue;
            for (var i = actions.Count - 1; i >= 0; i--)
                if (actions[i] is JsonObject action && action["permission"] is JsonValue pv && pv.GetValueKind() == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace((string?)pv) && !await GrantedAsync((string)pv!, AddressOf(action), request, ct))
                    actions.RemoveAt(i);
        }
    }

    /// <summary>SCRUM-1294: what <see cref="ActionExecutor.AccessAsync"/> answered for an action key and a set of roles during this render.</summary>
    private readonly Dictionary<string, bool> _mayRun = new(StringComparer.Ordinal);

    /// <summary>SCRUM-1294: the action key of a stored-action address (<c>/a/{key}</c>, a query or fragment cut off); null for any other value or an address with a placeholder.</summary>
    private static string? ActionKeyOf(JsonNode? value)
    {
        if (value is not JsonValue v || v.GetValueKind() != JsonValueKind.String || (string?)v is not { } address || !address.StartsWith("/a/", StringComparison.Ordinal)) return null;
        var key = address[3..];
        var cut = key.IndexOfAny(['?', '#']);
        if (cut >= 0) key = key[..cut];
        return key.Length == 0 || key.IndexOfAny(['/', '{', '}']) >= 0 ? null : key;
    }

    /// <summary>
    /// SCRUM-1294 (IB6b and every component that posts to an action address): an option named <c>...Url</c> (saveUrl, deleteUrl, moveUrl, uploadUrl, actionUrl) that holds a stored-action address
    /// <c>/a/{key}</c> is left out when the user may not run that action, so the component shows its read-only form (a preview without a pin save, a board without moves) instead of offering a
    /// post the server refuses. The answer is <see cref="ActionExecutor.AccessAsync"/>, the check <see cref="ActionExecutor.RunAsync"/> makes before the handler and the handler's own gate
    /// (one code path): forbidden or denied drops the option; an action that is not found or that only refuses the posted values keeps it. Without the executor (tests, the preview) nothing changes.
    /// </summary>
    private async Task KeepRunnableActionAddressesAsync(JsonObject options, PipelineRequest request, CancellationToken ct)
    {
        if (actionExecutor is null) return;
        foreach (var name in options.Select(o => o.Key).ToList())
        {
            if (name.Length <= 3 || !name.EndsWith("Url", StringComparison.Ordinal) || ActionKeyOf(options[name]) is not { } actionKey) continue;
            var cacheKey = string.Join(",", request.Roles.Order(StringComparer.Ordinal)) + "|" + request.UserName + "|" + actionKey;
            if (!_mayRun.TryGetValue(cacheKey, out var may))
            {
                var decided = await actionExecutor.AccessAsync(actionKey, new ActionInvocation(new Dictionary<string, string?>(), request.Culture, request.Roles, request.UserName), request.AppKey, ct);
                _mayRun[cacheKey] = may = decided is not (ActionAccess.Forbidden or ActionAccess.Denied);
            }
            if (!may) options.Remove(name);
        }
    }

    /// <summary>
    /// SCRUM-1012: the antiforgery field of the request for a component that posts a form (it declares an <c>antiforgery</c> option and the definition gives none),
    /// so a definition page can hold a form that posts to <c>/a/{key}</c>; null outside a request (tests, the preview).
    /// </summary>
    private JsonObject? AntiforgeryField()
    {
        if (antiforgery is null || http?.HttpContext is not { } context) return null;
        var tokens = antiforgery.GetAndStoreTokens(context);
        return tokens.RequestToken is null ? null : new JsonObject { ["name"] = tokens.FormFieldName ?? "__RequestVerificationToken", ["token"] = tokens.RequestToken };
    }

    public Task<RenderedPage> RenderAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, CancellationToken ct = default) => RenderAsync(page, request, culture, null, ct);

    /// <summary>SCRUM-1283: the same render, with <paramref name="observer"/> told what was decided about each part (<see cref="IPagePartObserver"/>); the markup is the same with or without it.</summary>
    public async Task<RenderedPage> RenderAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, IPagePartObserver? observer, CancellationToken ct = default)
    {
        var previous = CurrentObserver.Value;
        CurrentObserver.Value = observer;
        try { return await RenderCoreAsync(page, request, culture, ct); }
        finally { CurrentObserver.Value = previous; }
    }

    private async Task<RenderedPage> RenderCoreAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, CancellationToken ct)
    {
        var problems = new List<string>();
        var root = (JsonObject)page.Payload;
        var layoutKey = (string?)root["layout"];
        var layout = layoutKey is null ? null : await store.GetPublishedAsync("layout", layoutKey, page.Source.AppKey, ct);
        if (layout is null)
            return new RenderedPage("", TitleOf(page.Source.TitleJson, culture), [$"The layout \"{layoutKey}\" does not exist."]);

        var layoutRoot = (JsonObject)JsonNode.Parse(layout.PayloadJson)!["root"]!;
        var known = new HashSet<string>(StringComparer.Ordinal);
        CollectRegions(layoutRoot, known);
        var regions = await ResolveRegionsAsync(root, page.Source.AppKey, problems, ct, page.Source.Key);
        foreach (var name in regions.Select(r => r.Key).Where(n => !known.Contains(n)))
            problems.Add($"The page fills the region \"{name}\", which the layout \"{layoutKey}\" does not have.");

        var expressions = BuildContext(page, request);
        var html = new StringBuilder();
        await WriteNodeAsync(layoutRoot, regions, expressions, culture, html, problems, page.Source.AppKey, request, ct);
        return new RenderedPage(html.ToString(), TitleOf(page.Source.TitleJson, culture), problems);
    }

    private static void CollectRegions(JsonObject node, HashSet<string> into)
    {
        if (node["region"] is JsonValue r) { into.Add((string)r!); return; }
        if (node["children"] is JsonArray c) foreach (var child in c.OfType<JsonObject>()) CollectRegions(child, into);
    }

    private async Task WriteNodeAsync(JsonObject node, JsonObject regions, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, CancellationToken ct)
    {
        if (node["region"] is JsonValue regionName)
        {
            var rName = (string)regionName!;
            if (regions[rName] is JsonArray instances)
                await WriteRegionInstancesAsync(rName, instances, ctx, culture, html, problems, appKey, request, ct);
            else if (node["required"] is JsonValue req && req.GetValueKind() == JsonValueKind.True)
                problems.Add($"The required region \"{rName}\" is empty.");
            return;
        }

        var tag = (string?)node["tag"] ?? "div";
        html.Append('<').Append(tag);
        if (node["css"] is JsonValue css && !string.IsNullOrWhiteSpace((string)css!)) html.Append(" class=\"").Append(WebUtility.HtmlEncode((string)css!)).Append('"');
        if (node["attrs"] is JsonObject attrs)
            foreach (var a in attrs) html.Append(' ').Append(a.Key).Append("=\"").Append(WebUtility.HtmlEncode((string?)a.Value ?? "")).Append('"');
        html.Append('>');
        if (node["children"] is JsonArray children)
            foreach (var child in children.OfType<JsonObject>()) await WriteNodeAsync(child, regions, ctx, culture, html, problems, appKey, request, ct);
        html.Append("</").Append(tag).Append('>');
    }

    private const int MaxDepth = 4;

    /// <summary>
    /// Renders all instances of a region. Instances without a <c>tab</c> property render directly;
    /// instances with <c>"tab": { "key": "...", "label": { "en": "...", "fa": "..." } }</c> are grouped
    /// by key into a standard <c>[data-pems-tabs]</c> tablist/tabpanel container (SCRUM-857).
    /// Typed Baseline (SCRUM-938): the group has the baseline tab look; <c>"tab": { "variant": "minimal" }</c> on any tab of the group gives the whole group that look
    /// (the first valid variant other than <c>default</c> wins; SCRUM-1024: a legacy <c>type</c> is read as the variant), and a tab shows the live row count badge only with <c>"showCount": true</c> (F-03, opt-in; the baseline tabs had no counters).
    /// </summary>
    private async Task WriteRegionInstancesAsync(string regionName, JsonArray instances, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, CancellationToken ct)
    {
        var tabOrder = new List<string>();
        var tabLabels = new Dictionary<string, string>(StringComparer.Ordinal);
        var tabIcons = new Dictionary<string, string?>(StringComparer.Ordinal);
        var tabHideEmpty = new Dictionary<string, bool>(StringComparer.Ordinal);
        var tabShowCount = new Dictionary<string, bool>(StringComparer.Ordinal);
        string? groupType = null;
        var tabItems = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        string? openTab = null;   // SCRUM-889: the tab with "default": true opens first; none = the first tab
        var plain = new List<JsonObject>();

        foreach (var instance in instances.OfType<JsonObject>())
        {
            if (instance["tab"] is JsonObject tabObj && tabObj["key"] is JsonValue kv && kv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)kv))
            {
                var key = (string)kv!;
                if (!tabItems.TryGetValue(key, out var list))
                {
                    tabOrder.Add(key);
                    list = [];
                    tabItems[key] = list;
                    tabLabels[key] = ResolveTabLabel(tabObj["label"], key, culture);
                    tabIcons[key] = tabObj["icon"] is JsonValue iv && iv.GetValueKind() == JsonValueKind.String ? (string?)iv : null;
                    tabHideEmpty[key] = tabObj["hideWhenEmpty"] is JsonValue hv && hv.GetValueKind() == JsonValueKind.True;
                    tabShowCount[key] = tabObj["showCount"] is JsonValue scv && scv.GetValueKind() == JsonValueKind.True;
                    if (openTab is null && tabObj["default"] is JsonValue dv && dv.GetValueKind() == JsonValueKind.True) openTab = key;
                }
                if (groupType is null && ComponentLook.Named(ComponentLook.Of(tabObj, ComponentLook.Variant) ?? ComponentLook.Of(tabObj, ComponentLook.LegacyVariant)) is { } tabType && ComponentLook.IsValid(tabType)) groupType = tabType;
                list.Add(instance);
            }
            else plain.Add(instance);
        }
        await WriteInstanceListAsync(plain, ctx, culture, html, problems, appKey, request, ct);

        if (tabOrder.Count == 0) return;
        openTab ??= tabOrder[0];

        var groupId = WebUtility.HtmlEncode("region-tabs-" + regionName);
        html.Append("<div class=\"pems-tabs mt-3\" id=\"").Append(groupId).Append("\" data-pems-tabs");
        if (groupType is not null) html.Append(' ').Append(ComponentLook.AttributeOf(ComponentLook.Variant)).Append("=\"").Append(groupType).Append('"');
        html.Append('>');
        html.Append("<div class=\"pems-tabs__list\" role=\"tablist\">");
        for (var i = 0; i < tabOrder.Count; i++)
        {
            var key = tabOrder[i];
            var encKey = WebUtility.HtmlEncode(key);
            var active = key == openTab;
            html.Append("<button type=\"button\" role=\"tab\" id=\"").Append(groupId).Append("-tab-").Append(encKey)
                .Append("\" class=\"pems-tabs__tab\" data-tab-key=\"").Append(encKey)
                .Append("\" aria-controls=\"").Append(groupId).Append("-panel-").Append(encKey)
                .Append("\" aria-selected=\"").Append(active ? "true" : "false")
                .Append("\" tabindex=\"").Append(active ? "0" : "-1").Append('"');
            if (tabHideEmpty.GetValueOrDefault(key)) html.Append(" data-hide-empty=\"1\"");
            if (tabShowCount.GetValueOrDefault(key)) html.Append(" data-show-count=\"1\"");
            html.Append('>');
            if (!string.IsNullOrWhiteSpace(tabIcons.GetValueOrDefault(key)))
                html.Append("<i class=\"bi ").Append(WebUtility.HtmlEncode(tabIcons[key]!)).Append(" me-1\" aria-hidden=\"true\"></i>");
            html.Append(WebUtility.HtmlEncode(tabLabels[key])).Append("</button>");
        }
        html.Append("</div>");
        for (var i = 0; i < tabOrder.Count; i++)
        {
            var key = tabOrder[i];
            var encKey = WebUtility.HtmlEncode(key);
            var active = key == openTab;
            html.Append("<div role=\"tabpanel\" id=\"").Append(groupId).Append("-panel-").Append(encKey)
                .Append("\" class=\"pems-tabs__panel\" aria-labelledby=\"").Append(groupId).Append("-tab-").Append(encKey).Append('"');
            if (!active) html.Append(" hidden");
            html.Append('>');
            if (tabItems[key].Any(t => t["col"] is JsonObject)) await WriteInstanceListAsync(tabItems[key], ctx, culture, html, problems, appKey, request, ct);   // a tab laid out in columns
            else
                foreach (var inst in tabItems[key])
                {
                    var skipCount = inst["tab"] is JsonObject instTab && instTab["countInTab"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.False;
                    if (skipCount) html.Append("<div data-skip-tab-count=\"1\">");
                    await WriteInstanceAsync(inst, ctx, culture, html, problems, appKey, request, 0, ct);
                    if (skipCount) html.Append("</div>");
                }
            html.Append("</div>");
        }
        html.Append("</div>");
    }

    private static string ResolveTabLabel(JsonNode? labelNode, string fallbackKey, CultureInfo culture)
    {
        if (labelNode is JsonValue lv && lv.GetValueKind() == JsonValueKind.String) return (string)lv!;
        if (labelNode is JsonObject obj)
        {
            var lang = culture.TwoLetterISOLanguageName;
            if (obj[lang] is JsonValue v1 && v1.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v1)) return (string)v1!;
            if (obj["en"] is JsonValue v2 && v2.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v2)) return (string)v2!;
            if (obj["fa"] is JsonValue v3 && v3.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v3)) return (string)v3!;
        }
        return fallbackKey;
    }

    /// <summary>The regions of the page: those of its template (a component definition, SCRUM-589) with the template's arguments, then the page's own regions added after them.</summary>
    private async Task<JsonObject> ResolveRegionsAsync(JsonObject root, string appKey, List<string> problems, CancellationToken ct, string? pageKey = null)
    {
        var regions = new JsonObject();
        if (root["template"] is JsonValue tv && tv.GetValueKind() == JsonValueKind.String)
        {
            var key = (string)tv!;
            var definition = await store.GetPublishedAsync("component", key, appKey, ct);
            if (definition is null) problems.Add($"The template \"{key}\" does not exist.");
            else
                try
                {
                    foreach (var (name, list) in ComponentTemplate.ExpandRegions((JsonObject)JsonNode.Parse(definition.PayloadJson)!, root["args"] as JsonObject, pageKey, RegisteredOf(definition)))   // SCRUM-1242: ${page} defaults take the page key
                        regions[name] = list?.DeepClone();
                }
                catch (ComponentTemplateException ex) { problems.Add($"The template \"{key}\": {ex.Message}"); }
        }
        if (root["regions"] is JsonObject own)
            foreach (var (name, list) in own)
            {
                if (regions[name] is JsonArray existing && list is JsonArray more) foreach (var item in more) existing.Add(item?.DeepClone());
                else regions[name] = list?.DeepClone();
            }
        return regions;
    }

    /// <summary>
    /// SCRUM-944 (R6, baseline report and dashboard grids): consecutive instances with <c>"col": { "sm": 6, "md": 2, "lg": 8 }</c> share one registered <c>row</c>, each in a
    /// registered <c>col</c> with those widths; <c>"row": "new"</c> starts a new row. An instance without <c>col</c> is written as before, so a page without them is unchanged.
    /// </summary>
    private async Task WriteInstanceListAsync(IReadOnlyList<JsonObject> instances, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, CancellationToken ct)
    {
        var cells = new StringBuilder();
        async Task FlushRowAsync()
        {
            if (cells.Length == 0) return;
            html.Append(await FrameAsync("row", new JsonObject { ["gap"] = "3", ["css"] = "mb-3" }, cells.ToString(), culture));
            cells.Clear();
        }
        foreach (var instance in instances)
        {
            if (instance["col"] is not JsonObject col) { await FlushRowAsync(); await WriteInstanceAsync(instance, ctx, culture, html, problems, appKey, request, 0, ct); continue; }
            if (instance["row"] is JsonValue rv && rv.GetValueKind() == JsonValueKind.String && (string?)rv == "new") await FlushRowAsync();
            var widths = new JsonObject();
            foreach (var name in ColWidths)
                if (col[name] is JsonValue wv) widths[name == "xs" ? "span" : name] = wv.GetValueKind() == JsonValueKind.String ? (string?)wv : wv.ToJsonString();
            if (instance["bindings"] is JsonObject eb && eb["each"] is JsonObject)
            {
                // R6 (D-944-09): a part repeated per row with a col is a grid of tiles: every row in its own column (and its own card, when the part has one)
                var pieces = new List<string>();
                await WritePartAsync(instance, ctx, culture, new StringBuilder(), problems, appKey, request, 0, ct, pieces);
                foreach (var piece in pieces)
                    cells.Append(await FrameAsync("col", widths, instance["card"] is JsonObject eachCard ? await CardAsync(eachCard, piece, culture) : piece, culture));
                continue;
            }
            var inner = new StringBuilder();
            await WriteInstanceAsync(instance, ctx, culture, inner, problems, appKey, request, 0, ct);
            if (inner.Length == 0) continue;   // a hidden part leaves no empty column
            cells.Append(await FrameAsync("col", widths, inner.ToString(), culture));
        }
        await FlushRowAsync();
    }

    /// <summary>The breakpoints of <c>col</c>: xs is the width on the smallest screens.</summary>
    internal static readonly string[] ColWidths = ["xs", "sm", "md", "lg", "xl", "xxl"];

    /// <summary>A registered layout component (<c>row</c>, <c>col</c>, <c>content-card</c>, <c>heading</c>) around markup the renderer already produced: no hand-written frame markup.</summary>
    private async Task<string> FrameAsync(string component, JsonObject options, string inner, CultureInfo culture)
    {
        var parameters = catalog.ToParameters(component, options.ToJsonString());
        parameters["ChildContent"] = (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddMarkupContent(0, inner));
        return await renderer.RenderAsync(component, parameters, culture);
    }

    /// <summary>
    /// SCRUM-944 (R6): <c>"card": { "title": { "en": "...", "fa": "..." } }</c> puts the rendered part in the registered content card with a level-6 heading, as the baseline
    /// reports framed each chart and list; a part that renders nothing (hidden, not allowed) leaves no empty card.
    /// </summary>
    private async Task WriteInstanceAsync(JsonObject instance, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, int depth, CancellationToken ct)
    {
        if (instance["card"] is not JsonObject card) { await WritePartAsync(instance, ctx, culture, html, problems, appKey, request, depth, ct); return; }
        var inner = new StringBuilder();
        await WritePartAsync(instance, ctx, culture, inner, problems, appKey, request, depth, ct);
        if (inner.Length == 0) return;
        html.Append(await CardAsync(card, inner.ToString(), culture));
    }

    /// <summary>SCRUM-1283: tells the observer of this render, if any, what was decided about a part (a copy, so the observer never changes what is rendered).</summary>
    private void Observe(string id, JsonObject instance, JsonObject? options, string? hiddenBy)
    {
        if (CurrentObserver.Value is not { } observer) return;
        observer.Part(id, EntityJson.Str(instance["component"]) ?? "", (JsonObject)instance.DeepClone(),
            (JsonObject)(options ?? PEMS.UI.Abstractions.ComponentSettings.Options(instance)).DeepClone(), hiddenBy);
    }

    /// <summary>The registered content card with the level-6 heading of <c>card.title</c> around markup the renderer already produced.</summary>
    private async Task<string> CardAsync(JsonObject card, string inner, CultureInfo culture)
    {
        var title = ChartText(card["title"], culture);
        var heading = string.IsNullOrWhiteSpace(title) ? "" : await FrameAsync("heading", new JsonObject { ["level"] = 6, ["css"] = "mb-3" }, WebUtility.HtmlEncode(title), culture);
        return await FrameAsync("content-card", new JsonObject(), heading + inner, culture);
    }

    /// <param name="eachPieces">When given, a part with an <c>each</c> binding puts every row it renders here, one entry per row, instead of into <paramref name="html"/>.</param>
    private async Task WritePartAsync(JsonObject instance, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, int depth, CancellationToken ct, List<string>? eachPieces = null)
    {
        var id = (string?)instance["id"] ?? "?";
        try
        {
            if (instance["visible"] is JsonValue v && v.GetValueKind() == JsonValueKind.String
                && !ExpressionCompiler.Compile((string)v!, PageDefinitionKind.PageExpressionRoots).EvaluateCondition(ctx))
            {
                Observe(id, instance, null, "visible");
                return;
            }
            // SCRUM-1270: a part that names a permission (a new or edit button of a derived screen) is shown only to a user who has it
            if (instance["permission"] is JsonValue pv && pv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)pv)
                && !await GrantedAsync((string)pv!, AddressOf(PEMS.UI.Abstractions.ComponentSettings.Options(instance)), request, ct))
            {
                Observe(id, instance, null, "permission");
                return;
            }
            var component = (string)instance["component"]!;
            if (ComponentTemplate.IsDefinitionRef(component))
            {
                if (depth >= MaxDepth) { problems.Add($"Instance \"{id}\": component definitions are nested too deep."); return; }
                var key = ComponentTemplate.KeyOf(component);
                Observe(id, instance, null, null);   // SCRUM-1283: the container of a component definition; its parts follow
                var definition = await store.GetPublishedAsync("component", key, appKey, ct);
                if (definition is null) { problems.Add($"Instance \"{id}\": the component definition \"{key}\" does not exist."); return; }
                var children = ComponentTemplate.ExpandInstances((JsonObject)JsonNode.Parse(definition.PayloadJson)!, PEMS.UI.Abstractions.ComponentSettings.Options(instance), id, RegisteredOf(definition));
                foreach (var child in children.OfType<JsonObject>()) await WriteInstanceAsync(child, ctx, culture, html, problems, appKey, request, depth + 1, ct);
                return;
            }
            var options = RuntimeValues.Substitute(PEMS.UI.Abstractions.ComponentSettings.Options(instance), request) as JsonObject ?? new JsonObject();   // SCRUM-1217: settings, then inputs
            await KeepPermittedActionsAsync(options, request, ct);   // SCRUM-1270
            await KeepRunnableActionAddressesAsync(options, request, ct);   // SCRUM-1294: no post the run would refuse
            Observe(id, instance, options, null);   // SCRUM-1283
            if (options.ContainsKey(ComponentLook.LegacyVariant))
                ComponentLook.ReadLegacy(options, ComponentManifestCatalog.Declares(catalog.Get(component), ComponentLook.LegacyVariant));   // SCRUM-1024: a legacy type is the variant
            if (options["antiforgery"] is null && ComponentManifestCatalog.Declares(catalog.Get(component), "antiforgery") && AntiforgeryField() is { } field) options["antiforgery"] = field;   // SCRUM-1012
            var seen = WithRecord(ctx, []);   // SCRUM-1385: what a condition of a block reads
            if (instance["bindings"] is JsonObject bindings && bindings["record"] is JsonObject record)
            {
                var values = await ReadRecordAsync(record, request, appKey, id, problems, ct);
                if (values is null && problems.Any(p => p.StartsWith($"Instance \"{id}\": the record", StringComparison.Ordinal))) return;   // not allowed or invalid: the part is hidden
                if (values is not null)
                {
                    seen = WithRecord(ctx, values);
                    // SCRUM-944: "showWhen" decides over the record whether the part shows at all (the baseline hid a card without failures, a block for an empty list)
                    if (record["showWhen"] is JsonValue sw && sw.GetValueKind() == JsonValueKind.String
                        && !ExpressionCompiler.Compile((string)sw!, RecordExpressionRoots).EvaluateCondition(seen))
                        return;
                    // `map` feeds named options from row properties (a badge label, a number, a link); without it the whole row goes to `values` (the record view)
                    if (record["map"] is JsonObject map) ApplyMap(options, map, values);
                    // R6: a component without a values option (a notice shown by showWhen) gets no row; the record view gets the whole row
                    else if (ComponentManifestCatalog.Declares(catalog.Get(component), "values")) options["values"] = values;
                }
                // SCRUM-1185: no row: the inputs of "empty" (a fa/en text in the request's language), e.g. the "no employee is linked" message of my-profile
                else if (record["empty"] is JsonObject empty)
                    foreach (var (inputName, inputValue) in empty)
                        options[inputName] = inputValue is JsonObject text ? TitleOf(text.ToJsonString(), culture) : inputValue?.DeepClone();
            }
            if (!await PageBlocks.KeepShownAsync(options, seen, (permission, address) => GrantedAsync(permission, address, request, ct))) return;   // SCRUM-1385
            if (instance["bindings"] is JsonObject filterBindings && filterBindings["filterOptions"] is JsonArray filterOptions)
            {
                if (!await ApplyFilterOptionsAsync(filterOptions, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject chartBindings && chartBindings["chart"] is JsonObject chart)
            {
                var spec = await BuildChartAsync(chart, request, culture, appKey, id, problems, ct);
                if (spec is null) return;   // not allowed or invalid: the part is hidden
                options["spec"] = spec;
            }
            if (instance["bindings"] is JsonObject stepBindings && stepBindings["steps"] is JsonObject stepSource)
            {
                if (!await ApplyStepsAsync(stepSource, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject navBindings && navBindings["navItems"] is JsonObject navSource)
            {
                if (!await ApplyNavItemsAsync(navSource, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject threadBindings && threadBindings["threadItems"] is JsonObject threadSource)
            {
                if (!await ApplyThreadItemsAsync(threadSource, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject matrixBindings && matrixBindings["matrix"] is JsonObject matrix)
            {
                if (!await ApplyMatrixAsync(matrix, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject diagramBindings && diagramBindings["diagram"] is JsonObject diagram)
            {
                if (!await ApplyDiagramAsync(diagram, options, request, appKey, id, problems, ct)) return;   // SCRUM-1010; not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject actionBindings && actionBindings["workflowActions"] is JsonObject workflowActions)
            {
                if (!await ApplyWorkflowActionsAsync(workflowActions, options, request, appKey, id, problems, ct)) return;   // SCRUM-1012; not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject historyBindings && historyBindings["workflowHistory"] is JsonObject workflowHistory)
            {
                if (!await ApplyWorkflowHistoryAsync(workflowHistory, options, request, appKey, id, problems, ct)) return;   // SCRUM-1012; not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject eachBindings && eachBindings["each"] is JsonObject each)
            {
                // SCRUM-944: the part once per row of a grid data source, its options fed by `map` (a KPI tile per discipline, a chip per sub-type, a name + count line)
                var rows = await ReadRowsAsync(each, request, appKey, id, "rows", 20, problems, ct);
                if (rows is null) return;   // not allowed or invalid: the part is hidden
                if (each["map"] is not JsonObject eachMap) { problems.Add($"Instance \"{id}\": the each binding needs a map."); return; }
                var eachManifest = catalog.Get(component);
                foreach (var row in rows)
                {
                    var rowOptions = (JsonObject)options.DeepClone();
                    ApplyMap(rowOptions, eachMap, AsText(row));   // as a record: every value is text, so it fits a text option
                    var piece = ComponentLook.Stamp(await renderer.RenderAsync(component, catalog.ToParameters(component, rowOptions.ToJsonString()), culture),
                        ComponentManifestCatalog.Declares(eachManifest, ComponentLook.Variant) ? null : ComponentLook.Of(rowOptions, ComponentLook.Variant),
                        ComponentManifestCatalog.Declares(eachManifest, ComponentLook.Size) ? null : ComponentLook.Of(rowOptions, ComponentLook.Size),
                        ComponentManifestCatalog.Declares(eachManifest, ComponentLook.Css) ? null : ComponentLook.Of(rowOptions, ComponentLook.Css));
                    if (eachPieces is not null) eachPieces.Add(piece); else html.Append(piece);
                }
                return;
            }
            var parameters = catalog.ToParameters(component, options.ToJsonString());
            // SCRUM-934, Typed Baseline: the variant, size and (SCRUM-1217) css of the instance go on the component's root (a component that declares them handles them itself)
            var manifest = catalog.Get(component);
            html.Append(ComponentLook.Stamp(await renderer.RenderAsync(component, parameters, culture),
                ComponentManifestCatalog.Declares(manifest, ComponentLook.Variant) ? null : ComponentLook.Of(options, ComponentLook.Variant),
                ComponentManifestCatalog.Declares(manifest, ComponentLook.Size) ? null : ComponentLook.Of(options, ComponentLook.Size),
                ComponentManifestCatalog.Declares(manifest, ComponentLook.Css) ? null : ComponentLook.Of(options, ComponentLook.Css)));
        }
        catch (ExpressionException ex) { problems.Add($"Instance \"{id}\": {ex.Code}: {ex.Message}"); }
        catch (ComponentTemplateException ex) { problems.Add($"Instance \"{id}\": {ex.Message}"); }
        catch (ArgumentException ex) { problems.Add($"Instance \"{id}\": {ex.Message}"); }
    }

    /// <summary>
    /// A chart from the rows of a grid data source (SCRUM-619): <c>{ "source": "/d/key", "labelField": "month", "series": [{ "field": "count", "name": {en,fa}, "color": "..." }], "kind": "bar", "stacked": false,
    /// "top": 50, "sort": "-count", "ariaLabel": {en,fa}, "emptyText": {en,fa} }</c>. The rows are read through the same resolve and authorize steps as the grid, at most 200 of them.
    /// </summary>
    private async Task<JsonObject?> BuildChartAsync(JsonObject chart, PipelineRequest request, CultureInfo culture, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        var kind = chart["kind"] is JsonValue kv && kv.GetValueKind() == JsonValueKind.String ? (string)kv! : "bar";
        var labelField = (string?)chart["labelField"];
        var series = chart["series"] as JsonArray;
        // SCRUM-944: a gauge shows one number of the first row (valueField), with its unit, decimals and caption (centerLabel)
        if (kind == "gauge")
        {
            var valueField = chart["valueField"] is JsonValue vf && vf.GetValueKind() == JsonValueKind.String ? (string?)vf : null;
            if (string.IsNullOrWhiteSpace(valueField)) { problems.Add($"Instance \"{id}\": a gauge needs a valueField."); return null; }
            var gaugeRows = await ReadRowsAsync(chart, request, appKey, id, "chart", 1, problems, ct);
            if (gaugeRows is null) return null;
            var gauge = new JsonObject
            {
                ["kind"] = "gauge", ["ariaLabel"] = ChartText(chart["ariaLabel"], culture) ?? "", ["emptyText"] = ChartText(chart["emptyText"], culture) ?? "-",
                ["labels"] = new JsonArray(), ["series"] = new JsonArray(), ["stacked"] = false,
                ["centerLabel"] = ChartText(chart["centerLabel"], culture) ?? "",
                ["unit"] = chart["unit"] is JsonValue uv && uv.GetValueKind() == JsonValueKind.String ? (string?)uv : "%"
            };
            if (chart["decimals"] is JsonValue dv && dv.TryGetValue<int>(out var decimals)) gauge["decimals"] = Math.Clamp(decimals, 0, 4);
            if (gaugeRows.Count > 0 && double.TryParse(Cell(gaugeRows[0], valueField), NumberStyles.Float, CultureInfo.InvariantCulture, out var gv)) gauge["value"] = gv;
            return gauge;
        }
        if (string.IsNullOrWhiteSpace(labelField) || series is null || series.Count == 0)
        { problems.Add($"Instance \"{id}\": the chart binding needs a /d/ source, a labelField and series."); return null; }
        // SCRUM-944: othersLabel folds the rows past `top` into one "Other" (the baseline TopWithOthers); all rows (at most 200) are read for it
        var othersLabel = ChartText(chart["othersLabel"], culture);
        var top = chart["top"] is JsonValue tv && tv.TryGetValue<int>(out var t) ? Math.Clamp(t, 1, 200) : 50;
        var rows = await ReadRowsAsync(chart, request, appKey, id, "chart", othersLabel is null ? top : 200, problems, ct, othersLabel is null ? null : 200);
        if (rows is null) return null;
        if (othersLabel is not null && series.Count == 1 && rows.Count > top && (string?)series[0]?["field"] is { Length: > 0 } foldField)
        {
            double Number(JsonObject r) => double.TryParse(Cell(r, foldField), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0d;
            var ordered = rows.OrderByDescending(Number).ToList();
            var rest = ordered.Skip(top).Sum(Number);
            rows = ordered.Take(top).ToList();
            if (rest > 0) rows.Add(new JsonObject { [labelField] = othersLabel, [foldField] = rest });
        }
        var labels = new JsonArray();
        foreach (var r in rows) labels.Add(Cell(r, labelField));
        var outSeries = new JsonArray();
        foreach (var sd in series.OfType<JsonObject>())
        {
            var field = (string?)sd["field"];
            if (string.IsNullOrWhiteSpace(field)) continue;
            var values = new JsonArray();
            foreach (var r in rows) values.Add(double.TryParse(Cell(r, field), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0d);
            var entry = new JsonObject { ["name"] = ChartText(sd["name"], culture) ?? field, ["values"] = values };
            if (sd["color"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.String) entry["color"] = (string)cv!;
            outSeries.Add(entry);
        }
        var spec = new JsonObject
        {
            ["kind"] = kind, ["ariaLabel"] = ChartText(chart["ariaLabel"], culture) ?? "", ["emptyText"] = ChartText(chart["emptyText"], culture) ?? "-",
            ["labels"] = labels, ["series"] = outSeries,
            ["stacked"] = chart["stacked"] is JsonValue st && st.GetValueKind() == JsonValueKind.True
        };
        if (kind == "donut" && outSeries.Count > 0) spec["centerLabel"] = ChartText(chart["centerLabel"], culture) ?? (string?)outSeries[0]!["name"];
        // SCRUM-944: labels "yyyy-MM" shown as month names (Jalali in Persian); a colour per label from the chart palette (Low neutral, Critical negative)
        if (chart["monthly"] is JsonValue mv && mv.GetValueKind() == JsonValueKind.True) spec["monthly"] = true;
        if (chart["colors"] is JsonObject colorMap)
        {
            var colors = new JsonArray();
            foreach (var label in labels) colors.Add(colorMap[(string?)label ?? ""] is JsonValue cv && cv.GetValueKind() == JsonValueKind.String ? ChartColor((string)cv!) : null);
            spec["colors"] = colors;
        }
        return spec;
    }

    private static string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";

    /// <summary>A colour of the chart palette by its token (primary, secondary, tertiary, positive, negative, warning, neutral, accent); another value is used as given only when it is a CSS variable.</summary>
    internal static string? ChartColor(string token) => token switch
    {
        "primary" => PEMS.Web.Models.BkChartSpec.Primary,
        "secondary" => PEMS.Web.Models.BkChartSpec.Secondary,
        "tertiary" => PEMS.Web.Models.BkChartSpec.Tertiary,
        "positive" => PEMS.Web.Models.BkChartSpec.Positive,
        "negative" => PEMS.Web.Models.BkChartSpec.Negative,
        "warning" => PEMS.Web.Models.BkChartSpec.Warning,
        "neutral" => PEMS.Web.Models.BkChartSpec.Neutral,
        "accent" => PEMS.Web.Models.BkChartSpec.Accent,
        _ when token.StartsWith("var(--", StringComparison.Ordinal) && token.EndsWith(')') && !token.Contains(';') => token,
        _ => null
    };

    /// <summary>
    /// The rows of a grid data source for a binding (<c>source</c> with the page's filters, <c>sort</c>, <c>top</c>), read through the same resolve and authorize steps as the grid;
    /// null when the source is wrong or not allowed (the problem is recorded and the part is hidden).
    /// </summary>
    private async Task<List<JsonObject>?> ReadRowsAsync(JsonObject binding, PipelineRequest request, string appKey, string id, string what, int defaultTop, List<string> problems, CancellationToken ct, int? pageSize = null)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the {what} cannot be read here."); return null; }
        // batch 5: the source may carry the filters of the page (<c>/d/key?f.fromDate={{params.fromDate|url}}</c>), the same way the url of a grid does
        var source = RuntimeValues.Substitute(binding["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        if (key is null) { problems.Add($"Instance \"{id}\": the {what} binding needs a /d/ source."); return null; }
        var top = pageSize ?? (binding["top"] is JsonValue tv && tv.TryGetValue<int>(out var t) ? Math.Clamp(t, 1, 200) : defaultTop);
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", top.ToString(CultureInfo.InvariantCulture)) };
        if (binding["sort"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.String) query.Add(new("sort", (string)sv!));
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the {what} data is not allowed for this user."); return null;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the {what} source \"{key}\" does not exist."); return null;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the {what} request is invalid: {result.Error}"); return null;
        }
        return (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>().ToList();
    }

    /// <summary>
    /// Options from a row (SCRUM-600, SCRUM-944): <c>"option": "field"</c> takes the field's value; a value with <c>{field}</c> in it is a template, its fields replaced
    /// (URL-encoded when the template is a path, <c>/p/x?id={id}</c>); the option may be a path into the options (<c>blocks.0.href</c>).
    /// </summary>
    internal static void ApplyMap(JsonObject options, JsonObject map, JsonObject row)
    {
        foreach (var (option, property) in map)
        {
            if (property is not JsonValue pv || pv.GetValueKind() != JsonValueKind.String) continue;
            var text = (string)pv!;
            if (text.Contains('{'))
            {
                var path = text.StartsWith('/');
                SetOption(options, option, JsonValue.Create(MapField.Replace(text, m => { var v = Cell(row, m.Groups[1].Value); return path ? Uri.EscapeDataString(v) : v; }))!);
            }
            else if (row[text] is { } cell) SetOption(options, option, cell.DeepClone());
        }
    }

    private static readonly System.Text.RegularExpressions.Regex MapField = new("\\{([A-Za-z_][A-Za-z0-9_]*)\\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The roots a record binding's <c>showWhen</c> may read: the page's and <c>record</c>.</summary>
    internal static readonly string[] RecordExpressionRoots = [.. PageDefinitionKind.PageExpressionRoots, "record"];

    /// <summary>The page context with the record as <c>record</c>: numbers and true/false become values, an empty text is null.</summary>
    private static ExpressionContext WithRecord(ExpressionContext ctx, JsonObject values)
    {
        var record = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, node) in values)
        {
            var text = node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : node?.ToJsonString();
            record[name] = string.IsNullOrEmpty(text) ? null
                : text is "true" or "True" ? true : text is "false" or "False" ? false
                : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : text;
        }
        return new ExpressionContext(new Dictionary<string, object?>(ctx.Roots) { ["record"] = record }, ctx.Now);
    }

    /// <summary>
    /// SCRUM-835: the steps of a stepper from the rows of a grid data source: <c>{ "source": "/d/key?f.id={{params.id|url}}", "labelField": "stepLabel", "stateField": "step" }</c>; the state is done, current, upcoming or rejected (any other text is upcoming).
    /// At most 50 rows are read through the same resolve and authorize steps as the grid; the label is the same text in both languages (the operation already answers in the language of the request).
    /// </summary>
    private async Task<bool> ApplyStepsAsync(JsonObject steps, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the steps cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(steps["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        var labelField = (string?)steps["labelField"];
        var stateField = (string?)steps["stateField"];
        var detailField = steps["detailField"] is JsonValue dfv && dfv.GetValueKind() == JsonValueKind.String ? (string?)dfv : null;
        if (key is null || string.IsNullOrWhiteSpace(labelField) || string.IsNullOrWhiteSpace(stateField)) { problems.Add($"Instance \"{id}\": the steps binding needs a /d/ source, a labelField and a stateField."); return false; }
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "50") };
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the steps are not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the steps source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the steps request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var list = new JsonArray();
        foreach (var row in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var label = Cell(row, labelField);
            var state = Cell(row, stateField).ToLowerInvariant() is "done" or "current" or "rejected" ? Cell(row, stateField).ToLowerInvariant() : "upcoming";
            var step = new JsonObject { ["label"] = new JsonObject { ["en"] = label, ["fa"] = label }, ["state"] = state };
            if (detailField is not null && Cell(row, detailField) is { Length: > 0 } detail) step["detail"] = new JsonObject { ["en"] = detail, ["fa"] = detail };
            list.Add(step);
        }
        options["steps"] = list;
        return true;
    }

    /// <summary>
    /// SCRUM-845: the items of a nav rail from the rows of a grid data source: <c>{ "source": "/d/key", "labelField": "name", "href": "/p/letters?tagId={tagId}", "countField": "letterCount", "keyField": "tagId" }</c>;
    /// at most 100 rows are read through the same resolve and authorize steps as the grid. <c>{field}</c> in href is replaced by the url-encoded value of the row.
    /// </summary>
    private async Task<bool> ApplyNavItemsAsync(JsonObject nav, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the nav items cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(nav["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        var labelField = (string?)nav["labelField"];
        var href = (string?)nav["href"];
        if (key is null || string.IsNullOrWhiteSpace(labelField) || string.IsNullOrWhiteSpace(href)) { problems.Add($"Instance \"{id}\": the navItems binding needs a /d/ source, a labelField and an href."); return false; }
        var countField = (string?)nav["countField"];
        var keyField = (string?)nav["keyField"];
        var dotField = (string?)nav["dotField"];
        var depthField = (string?)nav["depthField"];
        var flagField = (string?)nav["flagField"];
        var flagIcon = (string?)nav["flagIcon"];
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "100") };
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the nav items are not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the nav items source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the nav items request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var list = new JsonArray();
        foreach (var row in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var label = Cell(row, labelField);
            var link = System.Text.RegularExpressions.Regex.Replace(href, @"\{([A-Za-z_][A-Za-z0-9_]*)\}", mm => Uri.EscapeDataString(Cell(row, mm.Groups[1].Value)));
            var item = new JsonObject { ["label"] = new JsonObject { ["en"] = label, ["fa"] = label }, ["href"] = link };
            if (!string.IsNullOrWhiteSpace(countField) && int.TryParse(Cell(row, countField), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)) item["count"] = count;
            if (!string.IsNullOrWhiteSpace(keyField)) item["key"] = Cell(row, keyField);
            if (!string.IsNullOrWhiteSpace(dotField) && Cell(row, dotField) is { Length: > 0 } dot) item["dotColor"] = dot;
            if (!string.IsNullOrWhiteSpace(depthField) && int.TryParse(Cell(row, depthField), NumberStyles.Integer, CultureInfo.InvariantCulture, out var depth) && depth > 0) item["depth"] = depth;
            if (!string.IsNullOrWhiteSpace(flagField) && !string.IsNullOrWhiteSpace(flagIcon) && Cell(row, flagField).Equals("true", StringComparison.OrdinalIgnoreCase)) item["flagIcon"] = flagIcon;
            list.Add(item);
        }
        options["items"] = list;
        return true;
    }

    /// <summary>
    /// SCRUM-845: the comments of a thread (comments-thread) from the rows of a grid data source:
    /// <c>{ "source": "/d/key?f.id={{params.id|url}}", "authorField": "sender", "textField": "text", "whenField": "date", "statusField": "kind", "toneField": "tone", "href": "/p/x?id={id}", "actionLabel": { "en": "Open", "fa": "باز کردن" } }</c>;
    /// at most 100 rows through the same resolve and authorize steps as the grid; the text is shown as plain text. <c>{field}</c> in href is replaced by the url-encoded value of the row.
    /// </summary>
    private async Task<bool> ApplyThreadItemsAsync(JsonObject thread, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the thread cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(thread["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        var authorField = (string?)thread["authorField"];
        var textField = (string?)thread["textField"];
        var whenField = (string?)thread["whenField"];
        if (key is null || string.IsNullOrWhiteSpace(authorField) || string.IsNullOrWhiteSpace(textField) || string.IsNullOrWhiteSpace(whenField)) { problems.Add($"Instance \"{id}\": the threadItems binding needs a /d/ source, an authorField, a textField and a whenField."); return false; }
        var statusField = (string?)thread["statusField"];
        var toneField = (string?)thread["toneField"];
        var href = (string?)thread["href"];
        var actionLabel = thread["actionLabel"] switch
        {
            JsonObject t => (string?)t[request.Culture] ?? (string?)t["en"],
            JsonValue t when t.GetValueKind() == JsonValueKind.String => (string?)t,
            _ => null
        };
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "100") };
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the thread is not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the thread source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the thread request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var list = new JsonArray();
        foreach (var row in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var comment = new JsonObject { ["author"] = Cell(row, authorField), ["text"] = Cell(row, textField) };
            if (DateTime.TryParse(Cell(row, whenField), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)) comment["when"] = when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "Z";   // the manifest wants a date-time with a zone; the clock value is kept as it is (the thread shows it unchanged)
            if (!string.IsNullOrWhiteSpace(statusField) && Cell(row, statusField) is { Length: > 0 } status) comment["status"] = status;
            if (!string.IsNullOrWhiteSpace(toneField) && Cell(row, toneField) is "success" or "danger" or "warning" or "info" or "neutral") comment["statusTone"] = Cell(row, toneField);
            if (!string.IsNullOrWhiteSpace(href) && !string.IsNullOrWhiteSpace(actionLabel))
            {
                comment["actionUrl"] = System.Text.RegularExpressions.Regex.Replace(href, @"\{([A-Za-z_][A-Za-z0-9_]*)\}", mm => Uri.EscapeDataString(Cell(row, mm.Groups[1].Value)));
                comment["actionLabel"] = actionLabel;
            }
            list.Add(comment);
        }
        options["comments"] = list;
        return true;
    }

    /// <summary>
    /// The cells of a matrix from the rows of a grid data source (SCRUM-627): <c>{ "source": "/d/key", "rowField": "assetId", "columnField": "criterion", "valueField": "score", "rowLabelField": "assetName",
    /// "columnLabelField": "criterion", "idField": "scoreId", "sort": "assetName" }</c>; at most 500 rows are read through the same resolve and authorize steps as the grid. The matrix options get rows, columns and cells.
    /// </summary>
    private async Task<bool> ApplyMatrixAsync(JsonObject matrix, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the matrix cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(matrix["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";   // SCRUM-835: the filters of the page travel with the source, as with a chart
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        string? F(string n) => matrix[n] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
        var rowField = F("rowField"); var colField = F("columnField"); var valueField = F("valueField");
        if (key is null || string.IsNullOrWhiteSpace(rowField) || string.IsNullOrWhiteSpace(colField) || string.IsNullOrWhiteSpace(valueField))
        { problems.Add($"Instance \"{id}\": the matrix binding needs a /d/ source, rowField, columnField and valueField."); return false; }
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "500") };
        if (F("sort") is { } sort) query.Add(new("sort", sort));
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the matrix data is not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the matrix source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the matrix request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string? field) => field is not null && row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        // SCRUM-1008: rows or columns the definition fixes (a 1 to 5 scale) are kept, so an empty cell still shows; otherwise they come from the rows read
        var fixedRows = options["rows"] is JsonArray fr && fr.Count > 0; var fixedCols = options["columns"] is JsonArray fc && fc.Count > 0;
        var rows = new JsonArray(); var cols = new JsonArray(); var cells = new JsonObject();
        var seenRows = new HashSet<string>(StringComparer.Ordinal); var seenCols = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var rk = Cell(item, rowField); var ck = Cell(item, colField);
            if (rk.Length == 0 || ck.Length == 0) continue;
            if (!fixedRows && seenRows.Add(rk)) rows.Add(new JsonObject { ["key"] = rk, ["label"] = Cell(item, F("rowLabelField") ?? rowField) });
            if (!fixedCols && seenCols.Add(ck)) cols.Add(new JsonObject { ["key"] = ck, ["label"] = Cell(item, F("columnLabelField") ?? colField) });
            var cell = new JsonObject { ["value"] = Cell(item, valueField) };
            if (F("idField") is { } idField) cell["id"] = Cell(item, idField);
            cells[rk + "|" + ck] = cell;
        }
        if (!fixedRows) options["rows"] = rows;
        if (!fixedCols) options["columns"] = cols;
        options["cells"] = cells;
        return true;
    }

    /// <summary>
    /// SCRUM-1012: the buttons of a <c>workflow-action-bar</c> from the <c>action</c> rows of a <c>record-workflow</c> data source:
    /// <c>{ "source": "/d/km-article-workflow?f.id={{params.id|url}}&amp;f.part=actions" }</c>. The bar posts <c>instanceId</c>, <c>actionType</c> and <c>comment</c> to its
    /// <c>action</c> (a <c>workflow.execute</c> action definition, <c>/a/{key}</c>) and comes back to this page. Without rows (no workflow, or no action for this user) the bar shows its <c>none</c> text.
    /// </summary>
    private async Task<bool> ApplyWorkflowActionsAsync(JsonObject binding, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        var rows = await ReadRowsAsync(binding, request, appKey, id, "workflow actions", 50, problems, ct);
        if (rows is null) return false;
        var actions = new JsonArray();
        string? instanceId = null;
        foreach (var row in rows.Where(r => Cell(r, "part") is "action" or ""))
        {
            if (Cell(row, "actionType") is not { Length: > 0 } actionType) continue;
            instanceId ??= Cell(row, "instanceId");
            var item = new JsonObject
            {
                ["actionType"] = actionType, ["label"] = Cell(row, "label") is { Length: > 0 } label ? label : actionType,
                ["tone"] = Cell(row, "tone") is "primary" or "success" or "danger" or "warning" or "secondary" ? Cell(row, "tone") : "primary",
                ["allowed"] = Cell(row, "allowed") is not ("false" or "False"), ["requireComment"] = Cell(row, "requireComment") is "true" or "True",
            };
            if (Cell(row, "deniedReason") is { Length: > 0 } denied) item["deniedReason"] = denied;
            if (Cell(row, "target") is { Length: > 0 } target) item["target"] = target;
            if (Cell(row, "confirm") is { Length: > 0 } confirm) item["confirm"] = confirm;
            actions.Add(item);
        }
        options["actions"] = actions;
        var fields = options["fields"] as JsonObject ?? new JsonObject();
        if (instanceId is { Length: > 0 }) fields["instanceId"] = instanceId;
        fields["returnUrl"] ??= PagePath(request);
        options["fields"] = fields;
        return true;
    }

    /// <summary>
    /// SCRUM-1012: the entries of a <c>workflow-history</c> from the <c>history</c> rows of a <c>record-workflow</c> data source (title, detail, actor, comment, when, tone):
    /// <c>{ "source": "/d/km-article-workflow?f.id={{params.id|url}}&amp;f.part=history" }</c>; newest first, at most 100.
    /// </summary>
    private async Task<bool> ApplyWorkflowHistoryAsync(JsonObject binding, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        var rows = await ReadRowsAsync(binding, request, appKey, id, "workflow history", 100, problems, ct);
        if (rows is null) return false;
        var entries = new JsonArray();
        foreach (var row in rows.Where(r => Cell(r, "part") is "history" or ""))
        {
            var title = Cell(row, "title") is { Length: > 0 } t ? t : Cell(row, "action");
            if (string.IsNullOrEmpty(title)) continue;
            // the engine keeps local times without an offset; the component's date-time needs one
            var when = DateTimeOffset.TryParse(Cell(row, "when"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at) ? at.ToString("o", CultureInfo.InvariantCulture) : null;
            if (when is null) continue;
            var rawTone = Cell(row, "tone");
            if (string.IsNullOrEmpty(rawTone))
            {
                var sig = (title + " " + Cell(row, "decision")).ToLowerInvariant();
                rawTone = sig.Contains("reject") || sig.Contains("return") ? "danger"
                    : sig.Contains("approve") || sig.Contains("issue") || sig.Contains("complete") ? "success"
                    : sig.Contains("comment") || sig.Contains("hold") || sig.Contains("revise") ? "warning"
                    : sig.Contains("submit") || sig.Contains("start") || sig.Contains("check") ? "info"
                    : "neutral";
            }
            var entry = new JsonObject { ["title"] = title, ["when"] = when, ["tone"] = rawTone };
            var detail = Cell(row, "detail");
            if (string.IsNullOrEmpty(detail))
            {
                var from = Cell(row, "from");
                var to = Cell(row, "to");
                if (!string.IsNullOrEmpty(from) || !string.IsNullOrEmpty(to))
                    detail = $"{(string.IsNullOrEmpty(from) ? "—" : from)} → {(string.IsNullOrEmpty(to) ? "—" : to)}";
            }
            if (!string.IsNullOrEmpty(detail)) entry["detail"] = detail;
            var actor = Cell(row, "actor") is { Length: > 0 } a ? a : Cell(row, "by");
            if (!string.IsNullOrEmpty(actor)) entry["actor"] = actor;
            if (Cell(row, "comment") is { Length: > 0 } comment) entry["comment"] = comment;
            entries.Add(entry);
        }
        options["entries"] = entries;
        return true;
    }

    /// <summary>The local address of the page being rendered, with its parameters (where a posted form comes back to).</summary>
    internal static string PagePath(PipelineRequest request)
    {
        var path = "/p/" + Uri.EscapeDataString(request.Key);
        var query = (request.Parameters ?? new Dictionary<string, string>()).Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)).ToList();
        return query.Count == 0 ? path : path + "?" + string.Join("&", query);
    }

    /// <summary>
    /// SCRUM-1010: the boxes and arrows of a layered diagram from grid data sources (permission-checked, at most 200 rows each):
    /// <c>{ "nodes": { "source": "/d/objectives", "idField": "id", "layerField": "perspective", "labelField": "title", "toneField": "status", "tones": { "onTrack": "success", "atRisk": "warning" },
    /// "url": "/p/objective?id={id}" }, "links": { "source": "/d/objective-links", "fromField": "causeId", "toField": "effectId", "labelField": "note" } }</c>. The layers stay as the definition gives them.
    /// </summary>
    private async Task<bool> ApplyDiagramAsync(JsonObject diagram, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        static string? F(JsonObject o, string n) => o[n] is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v) ? (string?)v : null;
        static string Cell(JsonObject row, string? field) => field is not null && row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        if (diagram["nodes"] is not JsonObject nodeBinding || F(nodeBinding, "layerField") is not { } layerField || F(nodeBinding, "labelField") is not { } labelField)
        { problems.Add($"Instance \"{id}\": the diagram binding needs nodes with a /d/ source, a layerField and a labelField."); return false; }
        var nodeRows = await ReadRowsAsync(nodeBinding, request, appKey, id, "diagram", 200, problems, ct);
        if (nodeRows is null) return false;
        var idField = F(nodeBinding, "idField") ?? "id";
        var toneField = F(nodeBinding, "toneField");
        var tones = nodeBinding["tones"] as JsonObject;
        var url = F(nodeBinding, "url");
        var nodes = new JsonArray();
        foreach (var row in nodeRows)
        {
            var nodeId = Cell(row, idField);
            if (nodeId.Length == 0) continue;
            var node = new JsonObject { ["id"] = nodeId, ["layer"] = Cell(row, layerField), ["label"] = Cell(row, labelField) };
            if (toneField is not null && Cell(row, toneField) is { Length: > 0 } toneValue) node["tone"] = tones is null ? toneValue : F(tones, toneValue);
            if (url is not null) node["url"] = System.Text.RegularExpressions.Regex.Replace(url, "\\{([A-Za-z0-9_]+)\\}", m => Uri.EscapeDataString(Cell(row, m.Groups[1].Value)));
            nodes.Add(node);
        }
        options["nodes"] = nodes;
        if (diagram["links"] is JsonObject linkBinding && F(linkBinding, "source") is not null)   // the arrows are optional
        {
            if (F(linkBinding, "fromField") is not { } fromField || F(linkBinding, "toField") is not { } toField)
            { problems.Add($"Instance \"{id}\": the diagram links need a /d/ source, a fromField and a toField."); return false; }
            var linkRows = await ReadRowsAsync(linkBinding, request, appKey, id, "diagram links", 200, problems, ct);
            if (linkRows is null) return false;
            var labelOf = F(linkBinding, "labelField");
            var links = new JsonArray();
            foreach (var row in linkRows)
            {
                var link = new JsonObject { ["from"] = Cell(row, fromField), ["to"] = Cell(row, toField) };
                if (labelOf is not null && Cell(row, labelOf) is { Length: > 0 } text) link["label"] = text;
                links.Add(link);
            }
            options["links"] = links;
        }
        return true;
    }

    /// <summary>A text of a definition for the request's language: a plain string, or an object with fa and en.</summary>
    private static string? ChartText(JsonNode? node, CultureInfo culture)
    {
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String) return (string)v!;
        if (node is not JsonObject o) return null;
        foreach (var k in new[] { culture.TwoLetterISOLanguageName, "fa", "en" })
            if (o[k] is JsonValue lv && lv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string)lv!)) return (string)lv!;
        return null;
    }

    /// <summary>
    /// The record a details part shows (SCRUM-600): <c>{ "source": "/d/key", "idField": "workOrderId", "id": "{{params.id}}" }</c> reads one row of a grid data source through the same
    /// resolve and authorize steps as the grid endpoint (so the user's permission and the row-level rules apply); null values mean the record was not found.
    /// </summary>
    /// <summary>
    /// The choices of the select filters of a <c>page-filters</c> bar (batch 5): <c>bindings.filterOptions</c> is a list of <c>{ field, source, valueField, labelField }</c>; the rows of the /d/ source (at most 200, read with the rights of the user)
    /// become the <c>options</c> of the field with that name. A value that is not text is shown as it is. SCRUM-767: a source that is a list of options (the same one a form field names) gives its
    /// options as they are, value and label in fa and en.
    /// </summary>
    private async Task<bool> ApplyFilterOptionsAsync(JsonArray bindings, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the filter choices cannot be read here."); return false; }
        if (options["fields"] is not JsonArray fields) return true;
        foreach (var binding in bindings.OfType<JsonObject>())
        {
            var field = (string?)binding["field"];
            var source = (string?)binding["source"];
            var valueField = (string?)binding["valueField"];
            var labelField = (string?)binding["labelField"];   // without one the label is the "label" of a row that has it (the rows of an options operation), else the value
            var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
            if (key is null || field is null || valueField is null) { problems.Add($"Instance \"{id}\": a filter choice binding needs a /d/ source, a field and a valueField."); return false; }
            if (optionLists is not null)
            {
                var (decided, list) = await optionLists.OptionsAsync(key, request with { AppKey = appKey }, ct);
                if (decided == OptionsAccess.Allowed)
                {
                    if (fields.OfType<JsonObject>().FirstOrDefault(f => (string?)f["name"] == field) is { } select) select["options"] = JsonSerializer.SerializeToNode(list, PemsJson.Options);
                    continue;
                }
                if (decided is not (OptionsAccess.NotOptions or OptionsAccess.Forbidden)) { problems.Add($"Instance \"{id}\": the filter choices of \"{field}\" are not available ({decided})."); return false; }
            }
            var result = await data.QueryAsync(key, [new("page", "1"), new("pageSize", "200")], request.Culture, request.Roles, request.UserName, appKey, ct);
            if (result.Status != DataStatus.Ok) { problems.Add($"Instance \"{id}\": the filter choices of \"{field}\" are not available ({result.Status})."); return false; }
            var choices = new JsonArray();
            foreach (var item in result.Items ?? [])
            {
                if (JsonSerializer.SerializeToNode(item) is not JsonObject row) continue;
                string Text(string name) => row[name] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v : v.ToJsonString().Trim('"')) ?? "" : "";
                var label = Text(labelField ?? (row.ContainsKey("label") ? "label" : valueField));
                choices.Add(new JsonObject { ["value"] = Text(valueField), ["label"] = new JsonObject { ["en"] = label, ["fa"] = label } });
            }
            if (fields.OfType<JsonObject>().FirstOrDefault(f => (string?)f["name"] == field) is { } target) target["options"] = choices;
        }
        return true;
    }

    /// <summary>
    /// SCRUM-845: a `map` key of a record binding names the option it feeds. A plain name sets that option (as before); a dot path sets a nested
    /// option, an array index included, so one row can feed several parts of one option ("items.0.count" is the count of the first folder of a
    /// rail). A path that does not exist in the options is left alone: the binding never creates items the definition did not declare.
    /// </summary>
    public static void SetOption(JsonObject options, string path, JsonNode value)
    {
        if (!path.Contains('.')) { options[path] = value; return; }
        var parts = path.Split('.');
        JsonNode? node = options;
        for (var i = 0; i < parts.Length - 1 && node is not null; i++)
            node = node is JsonArray array ? (int.TryParse(parts[i], out var index) && index >= 0 && index < array.Count ? array[index] : null)
                 : node is JsonObject obj ? obj[parts[i]] : null;
        var last = parts[^1];
        if (node is JsonObject target) target[last] = value;
        else if (node is JsonArray list && int.TryParse(last, out var at) && at >= 0 && at < list.Count) list[at] = value;
    }

    private async Task<JsonObject?> ReadRecordAsync(JsonObject record, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the record cannot be read here."); return null; }
        // batch 5: the source may carry the filters of the page (/d/key?f.x={{params.x|url}}), as the chart source does
        var source = RuntimeValues.Substitute(record["source"]?.DeepClone(), request) is JsonValue srcValue && srcValue.GetValueKind() == JsonValueKind.String ? (string?)srcValue : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qIndex and >= 0) { sourceQuery = source[(qIndex + 1)..]; source = source[..qIndex]; }
        var idField = (string?)record["idField"];
        var first = record["first"] is JsonValue fv && fv.GetValueKind() is JsonValueKind.True;   // batch 5: the first row of the source (a one-object read operation has no id)
        var recordId = RuntimeValues.Substitute(record["id"]?.DeepClone(), request) is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        if (key is null || (!first && string.IsNullOrWhiteSpace(idField))) { problems.Add($"Instance \"{id}\": the record binding needs a /d/ source and an idField."); return null; }
        if (!first && string.IsNullOrWhiteSpace(recordId)) return null;   // no id on the request: the part shows "not found"
        var recordQuery = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "1") };
        if (!first) recordQuery.Add(new("f." + idField, "eq:" + recordId));
        var recordExtra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in recordExtra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(recordExtra[name])) recordQuery.Add(new(name!, recordExtra[name]));
        var result = await data.QueryAsync(key, recordQuery, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the record is not allowed for this user."); return null;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the record source \"{key}\" does not exist."); return null;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the record request is invalid: {result.Error}"); return null;
        }
        if (result.Items is not { Count: > 0 }) return null;
        var row = JsonSerializer.SerializeToNode(result.Items[0]) as JsonObject;
        if (row is null) return null;
        return RecordNumberText.Apply(AsText(row), record);   // SCRUM-1087: "numbers"
    }

    /// <summary>A row with every value as text (null is empty), as the record of a details part sees it.</summary>
    private static JsonObject AsText(JsonObject row)
    {
        var values = new JsonObject();
        foreach (var (name, node) in row)
            values[name] = node is null ? "" : node is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? (string?)jv : node.ToJsonString().Trim('"');
        return values;
    }

    private static ExpressionContext BuildContext(ResolvedDefinition page, PipelineRequest request)
    {
        var roots = new Dictionary<string, object?>
        {
            ["user"] = new Dictionary<string, object?> { ["name"] = request.UserName, ["roles"] = request.Roles.ToList() },
            ["request"] = new Dictionary<string, object?> { ["culture"] = request.Culture, ["key"] = request.Key },
            ["params"] = request.Parameters is null ? new Dictionary<string, object?>() : request.Parameters.ToDictionary(p => p.Key, p => (object?)p.Value),
            ["values"] = new Dictionary<string, object?>(page.Hydrated),
            ["item"] = null
        };
        return new ExpressionContext(roots, DateTime.Today);
    }

    /// <summary>The title of the definition in the request's language (the two-letter code), else Persian, else English.</summary>
    public static string? TitleOf(string? titleJson, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(titleJson) || JsonNode.Parse(titleJson) is not JsonObject t) return null;
        var lang = culture.TwoLetterISOLanguageName;
        foreach (var k in new[] { lang, "fa", "en" })
            if (t[k] is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string)v!)) return (string)v!;
        return null;
    }
}
