using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>
/// SCRUM-1013: a picture of this site, <c>&lt;pems-image src="~/images/pems-logo.png" alt="PEMS" css="auth-hero-logo" /&gt;</c> writes the
/// <c>img</c> of the registered <c>image</c> component. <c>~/</c> is resolved against the application's base path; a path that is not of this
/// site writes nothing (the component's rule). Every other attribute the page wrote (id, loading, aria-*, data-*) is kept.
/// </summary>
[HtmlTargetElement("pems-image", TagStructure = TagStructure.WithoutEndTag)]
[PemsFacade(UiKeys.Image)]
public sealed class PemsImageTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("src")] public string? Src { get; set; }
    /// <summary>The text read when the picture is not seen (already localised by the view).</summary>
    [HtmlAttributeName("alt")] public string? Alt { get; set; }
    [HtmlAttributeName("css")] public string? Css { get; set; }
    /// <summary>Width and height in pixels; none keeps the picture's own size (the page's CSS sizes it).</summary>
    [HtmlAttributeName("size")] public int? Size { get; set; }

    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = default!;

    public override Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (pageClass, attrs) = ListRender.Page(output);
        var alt = string.IsNullOrEmpty(Alt) ? null : TranslatableText.Literal(System.Net.WebUtility.HtmlDecode(Alt));
        return ListRender.Replace<PemsImage>(renderer, output, new ImageOptions { Src = Resolve(Src), Alt = alt, Css = ListRender.Fold(Css, pageClass),
            Size = Size, Attributes = attrs });
    }

    private string? Resolve(string? src) =>
        src is not null && src.StartsWith("~/", StringComparison.Ordinal) ? ViewContext.HttpContext.Request.PathBase.Add(src[1..]).Value : src;
}
