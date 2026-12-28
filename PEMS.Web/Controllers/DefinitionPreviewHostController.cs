using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// The preview host (SCRUM-792, 787, 1269): the render of a component sample, of any version of a definition or of a whole change set, in either language,
/// either direction and either theme, with sample rows and no publish. It is generic infrastructure like the page host: nothing here knows a definition;
/// what is shown comes from <see cref="DraftPreview"/>. Needs <c>Definitions.View</c>; a draft is previewed with the rights of the person who may edit it,
/// never to anyone else. The result is a complete document so it can be opened in a tab or framed; it runs no script and can send no form
/// (<see cref="Policy"/>), so nothing is changed from it.
/// </summary>
[Route("preview")]
public sealed class DefinitionPreviewHostController(PageRenderer renderer, ComponentManifestCatalog catalog, DraftPreviews previews, IDefinitionAccess access,
    ICurrentUserService user) : Controller
{
    public const string Permission = "Definitions.View";

    /// <summary>SCRUM-1269: what the browser may do with a preview: show it. No script runs, no form is sent and nothing is fetched.</summary>
    public const string Policy =
        "default-src 'none'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; "
            + "form-action 'none'; base-uri 'none'; frame-ancestors 'self'";

    private static readonly TranslatableText NoScreen = TranslatableText.Of(("en", "There is no screen to show here: no page, form or flow."),
        ("fa", "صفحه، فرم یا گردش‌کاری برای نمایش نیست."));

    private static readonly Dictionary<string, TranslatableText> Kinds = new(StringComparer.Ordinal)
    {
        ["page"] = TranslatableText.Of(("en", "Page"), ("fa", "صفحه")), ["form"] = TranslatableText.Of(("en", "Form"), ("fa", "فرم")),
            ["workflow"] = TranslatableText.Of(("en", "Flow"), ("fa", "گردش‌کار")),
    };

    /// <summary>The options of the toggles: language (fa, en), direction (rtl, ltr; the language decides when absent), theme (light, dark).</summary>
    public sealed record PreviewOptions(string Culture, string Dir, string Theme)
    {
        public static PreviewOptions From(string? culture, string? dir, string? theme)
        {
            var c = culture is "en" ? "en" : "fa";
            return new PreviewOptions(c, dir is "rtl" or "ltr" ? dir : c == "fa" ? "rtl" : "ltr", theme is "dark" ? "dark" : "light");
        }
    }

    /// <summary>The page definition that shows one component with its sample options (SCRUM-792).</summary>
    public static JsonObject SamplePage(string componentKey, JsonNode? sample)
    {
        var instance = new JsonObject { ["id"] = "sample", ["component"] = componentKey, ["options"] = sample?.DeepClone() ?? new JsonObject() };
        PEMS.UI.Abstractions.ComponentSettings.Split(instance);   // SCRUM-1217: a rendered component is name + settings + inputs
        return new JsonObject { ["layout"] = "detail-page", ["regions"] = new JsonObject { ["content"] = new JsonArray(instance) } };
    }

    [HttpGet("component/{key}")]
    public async Task<IActionResult> Component(string key, string? culture, string? dir, string? theme, CancellationToken ct)
    {
        if (!await MayAsync(ct)) return Forbid();
        var manifest = catalog.All().FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
        if (manifest is null) return NotFound();
        var page = SamplePage(manifest.Key, manifest.Sample);
        var options = PreviewOptions.From(culture, dir, theme);
        var rendered = await renderer.RenderAsync(new ResolvedDefinition(new PublishedDefinition("page", manifest.Key, "core", 0, page.ToJsonString(),
            "preview"), page), RequestOf("page", manifest.Key, options), Speak(options), ct);
        return Page(options, $"/preview/component/{Uri.EscapeDataString(manifest.Key)}", manifest.Key, rendered);
    }

    /// <summary>
    /// A definition of any kind (<c>ref</c> = appKey:kind:key) as it will look: its open draft, else what is published, or its version <c>version</c>; with
    /// <c>set</c> every draft of that change set together. SCRUM-1269: <c>show</c> (kind:key) picks one of the screens they give, listed above the preview;
    /// else the one of the reference.
    /// </summary>
    [HttpGet("definition")]
    public async Task<IActionResult> Definition(string? @ref, int? version, int? set, string? show, string? culture, string? dir,
        string? theme, CancellationToken ct)
    {
        if (!await MayAsync(ct)) return Forbid();
        if ((set is { } id ? await previews.OfSetAsync(id, ct) : await previews.OfAsync(@ref ?? "", version, ct)) is not { } preview) return NotFound();
        var options = PreviewOptions.From(culture, dir, theme);
        var language = Speak(options);
        var screens = await preview.ScreensAsync(ct);
        var asked = string.Join('&', new[] { ("ref", @ref), ("version", version?.ToString(CultureInfo.InvariantCulture)),
            ("set", set?.ToString(CultureInfo.InvariantCulture)) }
            .Where(q => !string.IsNullOrEmpty(q.Item2)).Select(q => $"{q.Item1}={Uri.EscapeDataString(q.Item2!)}"));
        if (Shown(screens, show, @ref) is not { } screen)
            return Page(options, "/preview/definition?" + asked, @ref ?? "", new RenderedPage("", null, [NoScreen.Resolve(language)]));
        var rendered = await preview.RenderAsync(screen, RequestOf(screen.Kind, screen.Key, options, screen.AppKey), language, ct);
        var links = screens.Select(s => new PreviewLink($"{Kinds[s.Kind].Resolve(language)}: {PageRenderer.TitleOf(s.TitleJson, language) ?? s.Key}",
            $"/preview/definition?{asked}&show={Uri.EscapeDataString(s.Reference)}", s == screen)).ToList();
        return Page(options, $"/preview/definition?{asked}&show={Uri.EscapeDataString(screen.Reference)}",
            PageRenderer.TitleOf(screen.TitleJson, language) ?? screen.Key, rendered, links);
    }

    /// <summary>The screen to show first: the asked one, else the definition of the reference itself, else the first one of its model or module, else the
    /// first one.</summary>
    public static PreviewScreen? Shown(IReadOnlyList<PreviewScreen> screens, string? show, string? reference)
    {
        var parts = ServedDefinitions.Plain(reference).Split(':', 3);
        var (kind, key) = parts.Length == 3 ? (parts[1], parts[2]) : ("", "");
        return screens.FirstOrDefault(s => s.Reference == show) ?? screens.FirstOrDefault(s => (s.Kind, s.Key) == (kind, key))
            ?? screens.FirstOrDefault(s => s.Key == key) ?? screens.FirstOrDefault();
    }

    /// <summary>One screen of the preview: its name, its address and whether it is the one shown.</summary>
    public sealed record PreviewLink(string Text, string Href, bool On);

    private async Task<bool> MayAsync(CancellationToken ct)
        => await access.CanOpenAsync(Permission, User.Roles(), ct);

    private static CultureInfo Speak(PreviewOptions options)
        => CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(options.Culture);

    private PipelineRequest RequestOf(string kind, string key, PreviewOptions options, string appKey = "core")
        => new(kind, key, appKey, options.Culture, User.Roles(), user.UserName,
            Request.Query.Where(q => q.Key.Length <= 64 && q.Key is not ("ref" or "version" or "set" or "show" or "culture" or "dir" or "theme"))
                .ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal));

    private IActionResult Page(PreviewOptions options, string baseUrl, string title, RenderedPage page, IReadOnlyList<PreviewLink>? screens = null)
    {
        Response.Headers["Content-Security-Policy"] = Policy;
        return Content(Document(options, baseUrl, title, page, screens), "text/html; charset=utf-8");
    }

    /// <summary>The style sheets of the product a page needs to look as it will; <c>{dir}</c> is the right-to-left mark.</summary>
    private static readonly IReadOnlyList<string> Sheets =
    [
        "/lib/bootstrap/dist/css/bootstrap{dir}.min.css", "/lib/bootstrap-icons/bootstrap-icons.min.css",
        "/_content/PEMS.UI/tokens.css", "/_content/PEMS.UI/palette-tokens.css",
        "/_content/PEMS.UI/pems-ui.css", "/_content/PEMS.UI/pems-ui-minimal.css",
        "/_content/PEMS.UI/pems-ui-detail.css", "/_content/PEMS.UI/pems-ui-floating.css",
        "/css/site.css", "/css/site-sidebar.css", "/css/site-content.css", "/css/admin.css", "/css/admin-cards.css",
        "/css/pems-workspace.css", "/css/pems-themes.css", "/_content/PEMS.UI/pems-select.css",
    ];

    /// <summary>The preview document: toggles on top, the other screens of the same drafts under them, the rendered page below, what was wrong with the
    /// definition listed (a problem hides the part, it never breaks the preview). Pure.</summary>
    public static string Document(PreviewOptions o, string baseUrl, string title, RenderedPage page, IReadOnlyList<PreviewLink>? screens = null)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        string Link(string label, PreviewOptions next, bool on)
        {
            var join = baseUrl.Contains((char)63) ? "&amp;" : "?";
            return $"<a class=\"btn btn-sm {(on ? "btn-primary" : "btn-outline-secondary")}\" "
                + $"href=\"{E(baseUrl)}{join}culture={next.Culture}&amp;dir={next.Dir}&amp;theme={next.Theme}\">{E(label)}</a>";
        }
        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"").Append(o.Culture).Append("\" dir=\"").Append(o.Dir).Append("\" data-theme=\"").Append(o.Theme)
            .Append("\" data-bs-theme=\"").Append(o.Theme == "dark" ? "dark" : "light").Append("\">");
        html.Append("<head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
            .Append(E(title)).Append("</title>");
        foreach (var sheet in Sheets) html.Append("<link rel=\"stylesheet\" href=\"")
            .Append(sheet.Replace("{dir}", o.Dir == "rtl" ? ".rtl" : "")).Append("\">");
        html.Append("</head><body class=\"p-3\">");
        html.Append("<div class=\"d-flex flex-wrap gap-2 mb-3 pb-3 border-bottom\" role=\"toolbar\" dir=\"ltr\">");
        html.Append(Link("fa", o with { Culture = "fa", Dir = o.Dir }, o.Culture == "fa")).Append(Link("en", o with { Culture = "en" }, o.Culture == "en"));
        html.Append(Link("RTL", o with { Dir = "rtl" }, o.Dir == "rtl")).Append(Link("LTR", o with { Dir = "ltr" }, o.Dir == "ltr"));
        html.Append(Link("light", o with { Theme = "light" }, o.Theme == "light")).Append(Link("dark", o with { Theme = "dark" }, o.Theme == "dark"));
        html.Append("</div>");
        string Tab(PreviewLink s)
            => $"<li class=\"nav-item\"><a class=\"nav-link{(s.On ? " active" : "")}\" "
                + $"href=\"{E(s.Href)}&amp;culture={o.Culture}&amp;dir={o.Dir}&amp;theme={o.Theme}\">{E(s.Text)}</a></li>";
        if (screens is { Count: > 1 }) html.Append("<ul class=\"nav nav-tabs mb-3\">").AppendJoin("", screens.Select(Tab)).Append("</ul>");
        foreach (var problem in page.Problems) html.Append("<div class=\"alert alert-warning py-1\">").Append(E(problem)).Append("</div>");
        html.Append("<main>").Append(page.Html).Append("</main></body></html>");
        return html.ToString();
    }
}
