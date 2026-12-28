using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>What the page renderer produced: the page markup, the title for the request's language, and what was wrong with the definition (a problem hides the
/// part, it never breaks the page).</summary>
public sealed record RenderedPage(string Html, string? Title, IReadOnlyList<string> Problems);

/// <summary>Hears what the renderer decided about each part of a page, so a test reads the decisions of the real engine instead of a copy of them. Called once
/// per part instance it meets, nested template parts included.</summary>
public interface IPagePartObserver
{
    void Part(string id, string component, JsonObject instance, JsonObject options, string? hiddenBy);
}

/// <summary>The render stage of the pipeline for a page definition: the page names a layout (a definition of its own); the layout's containers are written
/// around the regions.</summary>
public sealed partial class PageRenderer(IPemsComponentRenderer renderer, ComponentManifestCatalog catalog, IDefinitionStore store,
    DataSourceExecutor? data = null,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery? antiforgery = null, Microsoft.AspNetCore.Http.IHttpContextAccessor? http = null,
        IDefinitionAccess? access = null,
    ActionExecutor? actionExecutor = null, FormOptionsHydrator? optionLists = null)
{
    private readonly PageBindings _bindings = new(data, optionLists);

    /// <summary>The server decides again when the action runs; without the access service (tests, a host without it) such a part or action is left out. the
    /// question is asked of the definition the part leads to (its <c>href</c> or <c>url</c>: <c>/a/{key}</c> an action, <c>/f/{key}</c> a form, <c>/p/{key}</c>
    /// a page, a slug address the definition it maps to, <see cref="ModelAddresses"/>), with the same kind and key as the host asks it, so the grants of that
    /// definition (allow or deny) count for the button as they count for the page, the form or the action.</summary>
    private readonly Dictionary<string, bool> _granted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Kind, string Key)?> _targets = new(StringComparer.Ordinal);
    /// <summary>The observer of the render running on this call path (a scope of one
    /// <see cref="RenderAsync(ResolvedDefinition, PipelineRequest, CultureInfo, IPagePartObserver?, CancellationToken)"/> call, never shared by two
    /// renders).</summary>
    private static readonly AsyncLocal<IPagePartObserver?> CurrentObserver = new();

    private async Task<bool> GrantedAsync(string permission, string? address, PageRender render)
    {
        if (access is null) return false;
        var roles = render.Request.Roles;
        var target = await TargetAsync(address, render.Request.AppKey, render.Ct);
        var key = string.Join(",", roles.Order(StringComparer.Ordinal)) + "|" + permission + "|" + target?.Kind + "|" + target?.Key;
        if (!_granted.TryGetValue(key, out var granted))
            _granted[key] = granted = target is { } t ? await access.CanOpenAsync(t.Kind, t.Key, permission, roles, render.Ct)
                : await access.CanOpenAsync(permission, roles, render.Ct);
        return granted;
    }

    private async Task<bool> MayAsync(JsonNode? node, JsonObject options, PageRender render)
        => Str(node) is not { } permission || string.IsNullOrWhiteSpace(permission) || await GrantedAsync(permission, AddressOf(options), render);

    private static readonly System.Text.RegularExpressions.Regex Placeholder = new(@"\{\{[^}]*\}\}|\{[^}]*\}",
        System.Text.RegularExpressions.RegexOptions.Compiled);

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
                async k => await store.GetPublishedAsync(SlugKinds.Screen, k, appKey, ct) is { } s ? (true, ModelAddresses.IsForm(s.PayloadJson))
                    : (false, false)) is { } host)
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

    /// <summary>The registered component of the same key when a customised row of it is served instead (null when the served one is the registered one, or none
    /// is registered), so a page written for the newer template binds against the row (<see cref="ComponentTemplate.Bind"/>).</summary>
    private static JsonObject? RegisteredOf(PublishedDefinition served)
        => RegisteredDefinitions.Get("component", served.Key, served.AppKey) is { } registered && registered.ContentHash != served.ContentHash
            ? JsonNode.Parse(registered.PayloadJson) as JsonObject : null;

    /// <summary>The address a part leads to: its <c>href</c>, else its <c>url</c>.</summary>
    private static string? AddressOf(JsonObject options) => Str(options["href"]) ?? Str(options["url"]);

    private async Task KeepPermittedActionsAsync(JsonObject options, PageRender render)
    {
        foreach (var holder in (options["columns"] as JsonArray ?? []).Append(options["hero"]).OfType<JsonObject>())
            foreach (var action in Objects(holder["actions"]).ToList())
                if (!await MayAsync(action["permission"], action, render)) ((JsonArray)holder["actions"]!).Remove(action);
    }

    private readonly Dictionary<string, bool> _mayRun = new(StringComparer.Ordinal);

    private static string? ActionKeyOf(JsonNode? value)
    {
        if (Str(value) is not { } address || !address.StartsWith("/a/", StringComparison.Ordinal)) return null;
        var key = address[3..].Split('?', '#')[0];
        return key.Length == 0 || key.IndexOfAny(['/', '{', '}']) >= 0 ? null : key;
    }

    /// <summary>An option named <c>...Url</c> (saveUrl, deleteUrl, moveUrl, uploadUrl, actionUrl) that holds a stored-action address <c>/a/{key}</c> is left
    /// out when the user may not run that action, so the component shows its read-only form (a preview without a pin save, a board without moves) instead of
    /// offering a post the server refuses.</summary>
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
                var decided = await actionExecutor.AccessAsync(actionKey,
                    new ActionInvocation(new Dictionary<string, string?>(), request.Culture, request.Roles, request.UserName), request.AppKey, render.Ct);
                _mayRun[cacheKey] = may = decided is not (ActionAccess.Forbidden or ActionAccess.Denied);
            }
            if (!may) options.Remove(name);
        }
    }

    /// <summary>The antiforgery field of the request for a component that posts a form (it declares an <c>antiforgery</c> option and the definition gives
    /// none), so a definition page can hold a form that posts to <c>/a/{key}</c>.</summary>
    private JsonObject? AntiforgeryField()
    {
        if (antiforgery is null || http?.HttpContext is not { } context) return null;
        var tokens = antiforgery.GetAndStoreTokens(context);
        return tokens.RequestToken is null ? null
            : new JsonObject { ["name"] = tokens.FormFieldName ?? "__RequestVerificationToken", ["token"] = tokens.RequestToken };
    }

    public Task<RenderedPage> RenderAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, CancellationToken ct = default)
        => RenderAsync(page, request, culture, null, ct);

    /// <summary>The same render, with <paramref name="observer"/> told what was decided about each part (<see cref="IPagePartObserver"/>); the markup is the
    /// same with or without it.</summary>
    public async Task<RenderedPage> RenderAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, IPagePartObserver? observer,
        CancellationToken ct = default)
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

        var render = new PageRender(request, page.Source.AppKey, culture, BuildContext(page, request), problems, ct) { Parts = new PageParts(renderer, culture) };
        var html = new StringBuilder();
        await WriteNodeAsync(layoutRoot, regions, render, html);
        return new RenderedPage(await render.Parts.FillAsync(html.ToString()), TitleOf(page.Source.TitleJson, culture), problems);
    }

    private async Task WriteInstanceAsync(JsonObject instance, PageRender render, StringBuilder html, int depth)
    {
        if (instance["card"] is not JsonObject card) { await WritePartAsync(instance, render, html, depth); return; }
        var inner = new StringBuilder();
        await WritePartAsync(instance, render.In("card:" + Str(instance["id"])), inner, depth);
        if (inner.Length > 0) html.Append(await CardAsync(card, inner.ToString(), render.Culture));
    }

    /// <summary>Tells the observer of this render, if any, what was decided about a part (a copy, so the observer never changes what is rendered).</summary>
    private void Observe(string id, JsonObject instance, JsonObject? options, string? hiddenBy)
    {
        if (CurrentObserver.Value is not { } observer) return;
        observer.Part(id, Str(instance["component"]) ?? "", (JsonObject)instance.DeepClone(),
            (JsonObject)(options ?? ComponentSettings.Options(instance)).DeepClone(), hiddenBy);
    }

    private async Task<string> CardAsync(JsonObject card, string inner, CultureInfo culture)
    {
        var title = TextOf(card["title"], culture);
        var heading = string.IsNullOrWhiteSpace(title) ? ""
            : await FrameAsync("heading", new JsonObject { ["level"] = 6, ["css"] = "mb-3" }, WebUtility.HtmlEncode(title), culture);
        return await FrameAsync("content-card", new JsonObject(), heading + inner, culture);
    }

    /// <param name="eachPieces">When given, a part with an <c>each</c> binding puts every row it renders here, one entry per row, instead of into
    /// <paramref name="html"/>.</param>
    private async Task WritePartAsync(JsonObject instance, PageRender page, StringBuilder html, int depth, List<string>? eachPieces = null)
    {
        var render = page with { Id = (string?)instance["id"] ?? "?" };
        try
        {
            if (Str(instance["visible"]) is { } visible
                && !ExpressionCompiler.Compile(visible, PageDefinitionKind.PageExpressionRoots).EvaluateCondition(render.Expressions))
            {
                Observe(render.Id, instance, null, "visible");
                return;
            }
            // a part that names a permission (a new or edit button of a derived screen) is shown only to a user who has it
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

    /// <summary>The roots a record binding's <c>showWhen</c> may read: the page's and <c>record</c>.</summary>
    internal static readonly string[] RecordExpressionRoots = [.. PageDefinitionKind.PageExpressionRoots, "record"];
}
