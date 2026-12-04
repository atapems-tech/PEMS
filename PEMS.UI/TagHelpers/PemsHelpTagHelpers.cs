using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>
/// MVC facade for <see cref="PemsHelpButton"/>: <c>&lt;pems-help-button help-key="@ViewData["HelpKey"]" /&gt;</c> in the topbar writes the button that opens the
/// help drawer, or nothing when the page names no help key (B12, SCRUM-1172).
/// </summary>
[HtmlTargetElement("pems-help-button", TagStructure = TagStructure.WithoutEndTag)]
[PemsFacade(UiKeys.HelpButton)]
public sealed class PemsHelpButtonTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("help-key")] public string? HelpKey { get; set; }
    [HtmlAttributeName("target")] public string Target { get; set; } = "pemsHelpDrawer";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (pageClass, attrs) = ListRender.Page(output);
        BlockTagHelper.Replace(output, await renderer.RenderAsync<PemsHelpButton>(new Dictionary<string, object?>
        {
            [nameof(PemsHelpButton.Options)] = new HelpButtonOptions { HelpKey = HelpKey, Target = Target, PageClass = pageClass, Attributes = attrs }
        }));
    }
}

/// <summary>
/// MVC facade for <see cref="PemsHelpDrawer"/>: <c>&lt;pems-help-drawer index-url="@Url.Action("Index", "Help")" /&gt;</c>, written after the topbar header, renders
/// the contextual help panel and the templates its script clones (B12, SCRUM-1172).
/// </summary>
[HtmlTargetElement("pems-help-drawer", TagStructure = TagStructure.WithoutEndTag)]
[PemsFacade(UiKeys.HelpDrawer)]
public sealed class PemsHelpDrawerTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("id")] public string Id { get; set; } = "pemsHelpDrawer";
    [HtmlAttributeName("index-url")] public string? IndexUrl { get; set; }
    [HtmlAttributeName("context-url")] public string? ContextUrl { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (pageClass, attrs) = ListRender.Page(output);
        var options = new HelpDrawerOptions { Id = Id, PageClass = pageClass, Attributes = attrs };
        if (!string.IsNullOrWhiteSpace(IndexUrl)) options = options with { IndexUrl = IndexUrl };
        if (!string.IsNullOrWhiteSpace(ContextUrl)) options = options with { ContextUrl = ContextUrl };
        BlockTagHelper.Replace(output, await renderer.RenderAsync<PemsHelpDrawer>(new Dictionary<string, object?>
        {
            [nameof(PemsHelpDrawer.Options)] = options
        }));
    }
}
