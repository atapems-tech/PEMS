using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>
/// MVC facade for <see cref="PemsContextButton"/>: <c>&lt;pems-context-button context-key="@ViewData["ContextKey"]" /&gt;</c> in the topbar writes the button that opens the
/// context drawer, or nothing when the page names no context key (B12, SCRUM-1172).
/// </summary>
[HtmlTargetElement("pems-context-button", TagStructure = TagStructure.WithoutEndTag)]
[PemsFacade(UiKeys.ContextButton)]
public sealed class PemsContextButtonTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("context-key")] public string? ContextKey { get; set; }
    [HtmlAttributeName("target")] public string Target { get; set; } = "pemsContextDrawer";
    [HtmlAttributeName("icon")] public string? Icon { get; set; }
    [HtmlAttributeName("texts")] public ContextTexts? Texts { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (pageClass, attrs) = ListRender.Page(output);
        var options = new ContextButtonOptions { Css = pageClass, ContextKey = ContextKey, Target = Target, Attributes = attrs };
        if (!string.IsNullOrWhiteSpace(Icon)) options = options with { Icon = Icon };
        if (Texts is not null) options = Texts.Apply(options);
        BlockTagHelper.Replace(output, await renderer.RenderAsync<PemsContextButton>(new Dictionary<string, object?>
        {
            [nameof(PemsContextButton.Options)] = options
        }));
    }
}

/// <summary>
/// MVC facade for <see cref="PemsContextDrawer"/>: <c>&lt;pems-context-drawer context-url="/x/context" article-url="/p/article?code={code}" index-url="/p/index" /&gt;</c>, written after the topbar header, renders
/// the context panel and the templates its script clones (B12, SCRUM-1172).
/// </summary>
[HtmlTargetElement("pems-context-drawer", TagStructure = TagStructure.WithoutEndTag)]
[PemsFacade(UiKeys.ContextDrawer)]
public sealed class PemsContextDrawerTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("id")] public string Id { get; set; } = "pemsContextDrawer";
    [HtmlAttributeName("index-url")] public string? IndexUrl { get; set; }
    [HtmlAttributeName("context-url")] public string? ContextUrl { get; set; }
    [HtmlAttributeName("article-url")] public string? ArticleUrl { get; set; }
    [HtmlAttributeName("icon")] public string? Icon { get; set; }
    [HtmlAttributeName("texts")] public ContextTexts? Texts { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (pageClass, attrs) = ListRender.Page(output);
        var options = new ContextDrawerOptions { Css = pageClass, Id = Id, Attributes = attrs };
        if (!string.IsNullOrWhiteSpace(IndexUrl)) options = options with { IndexUrl = IndexUrl };
        if (!string.IsNullOrWhiteSpace(ContextUrl)) options = options with { ContextUrl = ContextUrl };
        if (!string.IsNullOrWhiteSpace(ArticleUrl)) options = options with { ArticleUrl = ArticleUrl };
        if (!string.IsNullOrWhiteSpace(Icon)) options = options with { Icon = Icon };
        if (Texts is not null) options = Texts.Apply(options);
        BlockTagHelper.Replace(output, await renderer.RenderAsync<PemsContextDrawer>(new Dictionary<string, object?>
        {
            [nameof(PemsContextDrawer.Options)] = options
        }));
    }
}
