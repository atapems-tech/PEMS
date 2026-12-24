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
    private readonly PageBindings _bindings = new(data, optionLists);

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

    private async Task<bool> GrantedAsync(string permission, string? address, PageRender render)
    {
        if (access is null) return false;
        var roles = render.Request.Roles;
        var target = await TargetAsync(address, render.Request.AppKey, render.Ct);
        var key = string.Join(",", roles.Order(StringComparer.Ordinal)) + "|" + permission + "|" + target?.Kind + "|" + target?.Key;
        if (!_granted.TryGetValue(key, out var granted))
            _granted[key] = granted = target is { } t ? await access.CanOpenAsync(t.Kind, t.Key, permission, roles, render.Ct) : await access.CanOpenAsync(permission, roles, render.Ct);
        return granted;
    }

    /// <summary>Whether the user has the permission <paramref name="node"/> names for what <paramref name="options"/> lead to; true when it names none.</summary>
    private async Task<bool> MayAsync(JsonNode? node, JsonObject options, PageRender render)
        => KindChecks.Str(node) is not { } permission || string.IsNullOrWhiteSpace(permission) || await GrantedAsync(permission, AddressOf(options), render);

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
    private static string? AddressOf(JsonObject options) => KindChecks.Str(options["href"]) ?? KindChecks.Str(options["url"]);

    /// <summary>SCRUM-1270: the row actions of the grid columns (<c>columns[].actions[]</c>), and (SCRUM-1385) the actions in the head of a record (<c>hero.actions[]</c>), whose <c>permission</c> the user lacks are left out.</summary>
    private async Task KeepPermittedActionsAsync(JsonObject options, PageRender render)
    {
        foreach (var holder in (options["columns"] as JsonArray ?? []).Append(options["hero"]).OfType<JsonObject>())
            foreach (var action in (holder["actions"] as JsonArray ?? []).OfType<JsonObject>().ToList())
                if (!await MayAsync(action["permission"], action, render)) ((JsonArray)holder["actions"]!).Remove(action);
    }

    /// <summary>SCRUM-1294: what <see cref="ActionExecutor.AccessAsync"/> answered for an action key and a set of roles during this render.</summary>
    private readonly Dictionary<string, bool> _mayRun = new(StringComparer.Ordinal);

    /// <summary>SCRUM-1294: the action key of a stored-action address (<c>/a/{key}</c>, a query or fragment cut off); null for any other value or an address with a placeholder.</summary>
    private static string? ActionKeyOf(JsonNode? value)
    {
        if (KindChecks.Str(value) is not { } address || !address.StartsWith("/a/", StringComparison.Ordinal)) return null;
        var key = address[3..].Split('?', '#')[0];
        return key.Length == 0 || key.IndexOfAny(['/', '{', '}']) >= 0 ? null : key;
    }

    /// <summary>
    /// SCRUM-1294 (IB6b and every component that posts to an action address): an option named <c>...Url</c> (saveUrl, deleteUrl, moveUrl, uploadUrl, actionUrl) that holds a stored-action address
    /// <c>/a/{key}</c> is left out when the user may not run that action, so the component shows its read-only form (a preview without a pin save, a board without moves) instead of offering a
    /// post the server refuses. The answer is <see cref="ActionExecutor.AccessAsync"/>, the check <see cref="ActionExecutor.RunAsync"/> makes before the handler and the handler's own gate
    /// (one code path): forbidden or denied drops the option; an action that is not found or that only refuses the posted values keeps it. Without the executor (tests, the preview) nothing changes.
    /// </summary>
    private async Task KeepRunnableActionAddressesAsync(JsonObject options, PageRender render)
    {
        if (actionExecutor is null) return;
        var request = render.Request;
        foreach (var name in options.Select(o => o.Key).ToList())
        {
            if (name.Length <= 3 || !name.EndsWith("Url", StringComparison.Ordinal) || ActionKeyOf(options[name]) is not { } actionKey) continue;
            var cacheKey = string.Join(",", request.Roles.Order(StringComparer.Ordinal)) + "|" + request.UserName + "|" + actionKey;
            if (!_mayRun.TryGetValue(cacheKey, out var may))
            {
                var decided = await actionExecutor.AccessAsync(actionKey, new ActionInvocation(new Dictionary<string, string?>(), request.Culture, request.Roles, request.UserName), request.AppKey, render.Ct);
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

        var render = new PageRender(request, page.Source.AppKey, culture, BuildContext(page, request), problems, ct);
        var html = new StringBuilder();
        await WriteNodeAsync(layoutRoot, regions, render, html);
        return new RenderedPage(html.ToString(), TitleOf(page.Source.TitleJson, culture), problems);
    }

    private static void CollectRegions(JsonObject node, HashSet<string> into)
    {
        if (node["region"] is JsonValue r) { into.Add((string)r!); return; }
        if (node["children"] is JsonArray c) foreach (var child in c.OfType<JsonObject>()) CollectRegions(child, into);
    }

    private async Task WriteNodeAsync(JsonObject node, JsonObject regions, PageRender render, StringBuilder html)
    {
        if (node["region"] is JsonValue region)
        {
            var name = (string)region!;
            if (regions[name] is JsonArray instances) await WriteRegionInstancesAsync(name, instances, render, html);
            else if (KindChecks.IsTrue(node["required"])) render.Problems.Add($"The required region \"{name}\" is empty.");
            return;
        }

        var tag = (string?)node["tag"] ?? "div";
        html.Append('<').Append(tag);
        if (node["css"] is JsonValue css && !string.IsNullOrWhiteSpace((string)css!)) html.Append(" class=\"").Append(WebUtility.HtmlEncode((string)css!)).Append('"');
        foreach (var a in node["attrs"] as JsonObject ?? []) html.Append(' ').Append(a.Key).Append("=\"").Append(WebUtility.HtmlEncode((string?)a.Value ?? "")).Append('"');
        html.Append('>');
        foreach (var child in (node["children"] as JsonArray ?? []).OfType<JsonObject>()) await WriteNodeAsync(child, regions, render, html);
        html.Append("</").Append(tag).Append('>');
    }

    private const int MaxDepth = 4;

    /// <summary>One tab of a region: its key, the <c>tab</c> settings of its first instance (which name the tab) and its instances.</summary>
    private sealed record Tab(string Key, JsonObject Settings)
    {
        public List<JsonObject> Instances { get; } = [];
    }

    /// <summary>
    /// Renders all instances of a region. Instances without a <c>tab</c> property render directly;
    /// instances with <c>"tab": { "key": "...", "label": { "en": "...", "fa": "..." } }</c> are grouped
    /// by key into a standard <c>[data-pems-tabs]</c> tablist/tabpanel container (SCRUM-857).
    /// Typed Baseline (SCRUM-938): the group has the baseline tab look; <c>"tab": { "variant": "minimal" }</c> on any tab of the group gives the whole group that look
    /// (the first valid variant other than <c>default</c> wins; SCRUM-1024: a legacy <c>type</c> is read as the variant), and a tab shows the live row count badge only with <c>"showCount": true</c> (F-03, opt-in; the baseline tabs had no counters).
    /// </summary>
    private async Task WriteRegionInstancesAsync(string regionName, JsonArray instances, PageRender render, StringBuilder html)
    {
        var tabs = new List<Tab>();
        var plain = new List<JsonObject>();
        string? look = null;
        foreach (var instance in instances.OfType<JsonObject>())
        {
            if (instance["tab"] is not JsonObject settings || KindChecks.Str(settings["key"]) is not { } key || string.IsNullOrWhiteSpace(key)) { plain.Add(instance); continue; }
            if (tabs.Find(t => t.Key == key) is not { } tab) tabs.Add(tab = new Tab(key, settings));
            tab.Instances.Add(instance);
            if (look is null && ComponentLook.Named(ComponentLook.Of(settings, ComponentLook.Variant) ?? ComponentLook.Of(settings, ComponentLook.LegacyVariant)) is { } named && ComponentLook.IsValid(named)) look = named;
        }
        await WriteInstanceListAsync(plain, render, html);
        if (tabs.Count == 0) return;

        var open = tabs.Find(t => KindChecks.IsTrue(t.Settings["default"])) ?? tabs[0];   // SCRUM-889: the tab with "default": true opens first
        var groupId = WebUtility.HtmlEncode("region-tabs-" + regionName);
        html.Append($"<div class=\"pems-tabs mt-3\" id=\"{groupId}\" data-pems-tabs");
        if (look is not null) html.Append($" {ComponentLook.AttributeOf(ComponentLook.Variant)}=\"{look}\"");
        html.Append("><div class=\"pems-tabs__list\" role=\"tablist\">");
        foreach (var tab in tabs) WriteTabButton(tab, tab == open, groupId, render.Culture, html);
        html.Append("</div>");
        foreach (var tab in tabs)
        {
            var key = WebUtility.HtmlEncode(tab.Key);
            html.Append($"<div role=\"tabpanel\" id=\"{groupId}-panel-{key}\" class=\"pems-tabs__panel\" aria-labelledby=\"{groupId}-tab-{key}\"{(tab == open ? "" : " hidden")}>");
            await WriteTabInstancesAsync(tab, render, html);
            html.Append("</div>");
        }
        html.Append("</div>");
    }

    private static void WriteTabButton(Tab tab, bool open, string groupId, CultureInfo culture, StringBuilder html)
    {
        var key = WebUtility.HtmlEncode(tab.Key);
        html.Append($"<button type=\"button\" role=\"tab\" id=\"{groupId}-tab-{key}\" class=\"pems-tabs__tab\" data-tab-key=\"{key}\" aria-controls=\"{groupId}-panel-{key}\"");
        html.Append(open ? " aria-selected=\"true\" tabindex=\"0\"" : " aria-selected=\"false\" tabindex=\"-1\"");
        if (KindChecks.IsTrue(tab.Settings["hideWhenEmpty"])) html.Append(" data-hide-empty=\"1\"");
        if (KindChecks.IsTrue(tab.Settings["showCount"])) html.Append(" data-show-count=\"1\"");
        html.Append('>');
        if (KindChecks.Str(tab.Settings["icon"]) is { } icon && !string.IsNullOrWhiteSpace(icon)) html.Append($"<i class=\"bi {WebUtility.HtmlEncode(icon)} me-1\" aria-hidden=\"true\"></i>");
        html.Append(WebUtility.HtmlEncode(TextOf(tab.Settings["label"], culture) ?? tab.Key)).Append("</button>");
    }

    private async Task WriteTabInstancesAsync(Tab tab, PageRender render, StringBuilder html)
    {
        if (tab.Instances.Any(i => i["col"] is JsonObject)) { await WriteInstanceListAsync(tab.Instances, render, html); return; }   // a tab laid out in columns
        foreach (var instance in tab.Instances)
        {
            var skipCount = instance["tab"]!["countInTab"] is JsonValue counted && counted.GetValueKind() == JsonValueKind.False;
            if (skipCount) html.Append("<div data-skip-tab-count=\"1\">");
            await WriteInstanceAsync(instance, render, html, 0);
            if (skipCount) html.Append("</div>");
        }
    }

    /// <summary>SCRUM-1384: the source of the searched filter <paramref name="field"/> of the page or of its template; null when there is none.</summary>
    public async Task<string?> SearchedFilterAsync(ResolvedDefinition page, string field, string appKey, CancellationToken ct)
        => page.Payload is JsonObject root ? PageFilterChoices.SearchedSource(await ResolveRegionsAsync(root, appKey, [], ct, page.Source.Key), field) : null;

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
    private async Task WriteInstanceListAsync(IReadOnlyList<JsonObject> instances, PageRender render, StringBuilder html)
    {
        var cells = new StringBuilder();
        async Task FlushRowAsync()
        {
            if (cells.Length == 0) return;
            html.Append(await FrameAsync("row", new JsonObject { ["gap"] = "3", ["css"] = "mb-3" }, cells.ToString(), render.Culture));
            cells.Clear();
        }
        foreach (var instance in instances)
        {
            if (instance["col"] is not JsonObject col) { await FlushRowAsync(); await WriteInstanceAsync(instance, render, html, 0); continue; }
            if (KindChecks.Str(instance["row"]) == "new") await FlushRowAsync();
            var widths = new JsonObject();
            foreach (var name in ColWidths)
                if (col[name] is JsonValue width) widths[name == "xs" ? "span" : name] = KindChecks.Str(width) ?? width.ToJsonString();
            if ((instance["bindings"] as JsonObject)?["each"] is JsonObject)
            {
                // R6 (D-944-09): a part repeated per row with a col is a grid of tiles: every row in its own column
                var pieces = new List<string>();
                await WritePartAsync(instance, render, new StringBuilder(), 0, pieces);
                foreach (var piece in pieces)
                    cells.Append(await FrameAsync("col", widths, instance["card"] is JsonObject card ? await CardAsync(card, piece, render.Culture) : piece, render.Culture));
                continue;
            }
            var inner = new StringBuilder();
            await WriteInstanceAsync(instance, render, inner, 0);
            if (inner.Length > 0) cells.Append(await FrameAsync("col", widths, inner.ToString(), render.Culture));   // a hidden part leaves no empty column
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
    private async Task WriteInstanceAsync(JsonObject instance, PageRender render, StringBuilder html, int depth)
    {
        if (instance["card"] is not JsonObject card) { await WritePartAsync(instance, render, html, depth); return; }
        var inner = new StringBuilder();
        await WritePartAsync(instance, render, inner, depth);
        if (inner.Length > 0) html.Append(await CardAsync(card, inner.ToString(), render.Culture));
    }

    /// <summary>SCRUM-1283: tells the observer of this render, if any, what was decided about a part (a copy, so the observer never changes what is rendered).</summary>
    private void Observe(string id, JsonObject instance, JsonObject? options, string? hiddenBy)
    {
        if (CurrentObserver.Value is not { } observer) return;
        observer.Part(id, EntityJson.Str(instance["component"]) ?? "", (JsonObject)instance.DeepClone(),
            (JsonObject)(options ?? ComponentSettings.Options(instance)).DeepClone(), hiddenBy);
    }

    /// <summary>The registered content card with the level-6 heading of <c>card.title</c> around markup the renderer already produced.</summary>
    private async Task<string> CardAsync(JsonObject card, string inner, CultureInfo culture)
    {
        var title = TextOf(card["title"], culture);
        var heading = string.IsNullOrWhiteSpace(title) ? "" : await FrameAsync("heading", new JsonObject { ["level"] = 6, ["css"] = "mb-3" }, WebUtility.HtmlEncode(title), culture);
        return await FrameAsync("content-card", new JsonObject(), heading + inner, culture);
    }

    /// <param name="eachPieces">When given, a part with an <c>each</c> binding puts every row it renders here, one entry per row, instead of into <paramref name="html"/>.</param>
    private async Task WritePartAsync(JsonObject instance, PageRender page, StringBuilder html, int depth, List<string>? eachPieces = null)
    {
        var render = page with { Id = (string?)instance["id"] ?? "?" };
        try
        {
            if (KindChecks.Str(instance["visible"]) is { } visible && !ExpressionCompiler.Compile(visible, PageDefinitionKind.PageExpressionRoots).EvaluateCondition(render.Expressions))
            {
                Observe(render.Id, instance, null, "visible");
                return;
            }
            // SCRUM-1270: a part that names a permission (a new or edit button of a derived screen) is shown only to a user who has it
            if (!await MayAsync(instance["permission"], ComponentSettings.Options(instance), render))
            {
                Observe(render.Id, instance, null, "permission");
                return;
            }
            var component = (string)instance["component"]!;
            if (ComponentTemplate.IsDefinitionRef(component)) { await WriteDefinitionAsync(instance, component, render, html, depth); return; }
            await foreach (var piece in PiecesAsync(instance, component, render, depth))
            {
                if (eachPieces is null) html.Append(piece);
                else eachPieces.Add(piece);
            }
        }
        catch (ExpressionException ex) { render.Problem($"{ex.Code}: {ex.Message}"); }
        catch (Exception ex) when (ex is ComponentTemplateException or ArgumentException) { render.Problem(ex.Message); }
    }

    /// <summary>The parts of the component definition an instance names, written in its place.</summary>
    private async Task WriteDefinitionAsync(JsonObject instance, string component, PageRender render, StringBuilder html, int depth)
    {
        if (depth >= MaxDepth) { render.Problem("component definitions are nested too deep."); return; }
        var key = ComponentTemplate.KeyOf(component);
        Observe(render.Id, instance, null, null);   // SCRUM-1283: the container of a component definition; its parts follow
        var definition = await store.GetPublishedAsync("component", key, render.AppKey, render.Ct);
        if (definition is null) { render.Problem($"the component definition \"{key}\" does not exist."); return; }
        var children = ComponentTemplate.ExpandInstances((JsonObject)JsonNode.Parse(definition.PayloadJson)!, ComponentSettings.Options(instance), render.Id, RegisteredOf(definition));
        foreach (var child in children.OfType<JsonObject>()) await WriteInstanceAsync(child, render, html, depth + 1);
    }

    /// <summary>The markup of a registered component with what the user may read: once, or once per row of an <c>each</c> binding; nothing when the part is hidden.</summary>
    private async IAsyncEnumerable<string> PiecesAsync(JsonObject instance, string component, PageRender render, int depth)
    {
        var options = RuntimeValues.Substitute(ComponentSettings.Options(instance), render.Request) as JsonObject ?? [];   // SCRUM-1217: settings, then inputs
        await KeepPermittedActionsAsync(options, render);   // SCRUM-1270
        await KeepRunnableActionAddressesAsync(options, render);   // SCRUM-1294: no post the run would refuse
        Observe(render.Id, instance, options, null);   // SCRUM-1283
        var manifest = catalog.Get(component);
        if (options.ContainsKey(ComponentLook.LegacyVariant)) ComponentLook.ReadLegacy(options, ComponentManifestCatalog.Declares(manifest, ComponentLook.LegacyVariant));   // SCRUM-1024: a legacy type is the variant
        if (options["antiforgery"] is null && ComponentManifestCatalog.Declares(manifest, "antiforgery") && AntiforgeryField() is { } token) options["antiforgery"] = token;   // SCRUM-1012
        var bindings = instance["bindings"] as JsonObject ?? [];
        var seen = WithRecord(render.Expressions, []);   // SCRUM-1385: what a condition of a block reads
        if (bindings["record"] is JsonObject record)
        {
            var (allowed, row) = await _bindings.RecordAsync(render, record);
            if (!allowed) yield break;
            if (row is not null) seen = WithRecord(render.Expressions, row);
            // SCRUM-944: "showWhen" decides over the record whether the part shows at all (the baseline hid a card without failures, a block for an empty list)
            if (row is not null && KindChecks.Str(record["showWhen"]) is { } showWhen && !ExpressionCompiler.Compile(showWhen, RecordExpressionRoots).EvaluateCondition(seen)) yield break;
            ApplyRecord(options, record, row, manifest, render.Culture);
        }
        if (!await PageBlocks.KeepShownAsync(options, seen, (permission, address) => GrantedAsync(permission, address, render))) yield break;   // SCRUM-1385
        if (!await _bindings.ApplyAsync(render, bindings, options, searches: depth == 0)) yield break;
        if (bindings["each"] is not JsonObject each)
        {
            yield return await MarkupAsync(component, manifest, options, render.Culture);
            yield break;
        }
        if (await _bindings.EachAsync(render, each) is not { } rows) yield break;
        if (each["map"] is not JsonObject map) { render.Problem("the each binding needs a map."); yield break; }
        foreach (var row in rows)
        {
            var own = (JsonObject)options.DeepClone();
            PageBindings.ApplyMap(own, map, PageBindings.AsText(row));   // as a record: every value is text, so it fits a text option
            yield return await MarkupAsync(component, manifest, own, render.Culture);
        }
    }

    /// <summary>
    /// The options a bound record gives: <c>map</c> feeds named options from row properties (a badge label, a number, a link); without it the whole row goes to <c>values</c> of a component that has it (the
    /// record view). SCRUM-1185: no row: the inputs of <c>empty</c> (a fa/en text in the request's language), for example "no employee is linked".
    /// </summary>
    private static void ApplyRecord(JsonObject options, JsonObject record, JsonObject? row, ComponentManifest manifest, CultureInfo culture)
    {
        if (row is null)
            foreach (var (name, value) in record["empty"] as JsonObject ?? []) options[name] = value is JsonObject text ? TextOf(text, culture) : value?.DeepClone();
        else if (record["map"] is JsonObject map) PageBindings.ApplyMap(options, map, row);
        else if (ComponentManifestCatalog.Declares(manifest, "values")) options["values"] = row;
    }

    /// <summary>The component with its options. Typed Baseline (SCRUM-934): the variant, size and (SCRUM-1217) css a component does not map itself go on its root.</summary>
    private async Task<string> MarkupAsync(string component, ComponentManifest manifest, JsonObject options, CultureInfo culture)
    {
        string? Look(string option) => ComponentManifestCatalog.Declares(manifest, option) ? null : ComponentLook.Of(options, option);
        var html = await renderer.RenderAsync(component, catalog.ToParameters(component, options.ToJsonString()), culture);
        return ComponentLook.Stamp(html, Look(ComponentLook.Variant), Look(ComponentLook.Size), Look(ComponentLook.Css));
    }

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

    /// <summary>A text of a definition for the request's language: a plain string, or an object with fa and en (else Persian, then English); null when there is none.</summary>
    internal static string? TextOf(JsonNode? node, CultureInfo culture)
    {
        if (node is not JsonObject texts) return KindChecks.Str(node);
        return new[] { culture.TwoLetterISOLanguageName, "fa", "en" }.Select(k => KindChecks.Str(texts[k])).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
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
    public static string? TitleOf(string? titleJson, CultureInfo culture) => string.IsNullOrWhiteSpace(titleJson) ? null : TextOf(JsonNode.Parse(titleJson), culture);
}
