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
    ActionExecutor? actionExecutor = null, FormOptionsHydrator? optionLists = null, ParameterSettings? choices = null)
{
    private readonly PageBindings _bindings = new(data, optionLists);

    /// <summary>The observer of the render running on this call path (a scope of one
    /// <see cref="RenderAsync(ResolvedDefinition, PipelineRequest, CultureInfo, IPagePartObserver?, CancellationToken)"/> call, never shared by two
    /// renders).</summary>
    private static readonly AsyncLocal<IPagePartObserver?> CurrentObserver = new();

    /// <summary>The antiforgery field of the request for a component that posts a form (it declares an <c>antiforgery</c> option and the definition gives
    /// none), so a definition page can hold a form that posts to <c>/a/{key}</c>.</summary>
    private JsonObject? AntiforgeryField()
    {
        if (antiforgery is null || http?.HttpContext is not { } context) return null;
        var tokens = antiforgery.GetAndStoreTokens(context);
        return tokens.RequestToken is null ? null
            : new JsonObject { ["name"] = tokens.FormFieldName ?? "__RequestVerificationToken", ["token"] = tokens.RequestToken };
    }

    /// <param name="drawn">Regions of the layout that are drawn already, as their markup.</param>
    public Task<RenderedPage> RenderAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, CancellationToken ct = default,
        IReadOnlyDictionary<string, string>? drawn = null)
        => RenderAsync(page, request, culture, null, ct, drawn);

    /// <summary>The same render, with <paramref name="observer"/> told what was decided about each part (<see cref="IPagePartObserver"/>); the markup is the
    /// same with or without it.</summary>
    public async Task<RenderedPage> RenderAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, IPagePartObserver? observer,
        CancellationToken ct = default, IReadOnlyDictionary<string, string>? drawn = null)
    {
        var previous = CurrentObserver.Value;
        CurrentObserver.Value = observer;
        try { return await RenderCoreAsync(page, request, culture, ct, drawn); }
        finally { CurrentObserver.Value = previous; }
    }

    private async Task<RenderedPage> RenderCoreAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, CancellationToken ct,
        IReadOnlyDictionary<string, string>? drawn)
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
        var regions = await ResolveRegionsAsync(root, page.Source.AppKey, request.Roles, problems, ct, page.Source.Key);
        foreach (var name in regions.Select(r => r.Key).Where(n => !known.Contains(n)))
            problems.Add($"The page fills the region \"{name}\", which the layout \"{layoutKey}\" does not have.");

        var render = new PageRender(request, page.Source.AppKey, culture, BuildContext(page, request), problems, ct)
            { Parts = new PageParts(renderer, culture), Drawn = drawn };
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
                && !ExpressionCompiler.Compile(visible, PageDefinitionPart.PageExpressionRoots).EvaluateCondition(render.Expressions))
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
        catch (Exception ex) when (ex is ComponentTemplateException or ArgumentException or KeyNotFoundException) { render.Problem(ex.Message); }
    }

    /// <summary>The roots a record binding's <c>showWhen</c> may read: the page's and <c>record</c>.</summary>
    internal static readonly string[] RecordExpressionRoots = [.. PageDefinitionPart.PageExpressionRoots, "record"];
}
