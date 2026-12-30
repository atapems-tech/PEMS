using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>
/// MVC facade for <see cref="PemsBadge"/>: <c>&lt;pems-badge tone="warning" css="ms-1"&gt;page text&lt;/pems-badge&gt;</c>.
/// The text between the tags stays in the page (it is a status name or a count the page computed); the component supplies the element and its colour classes.
/// </summary>
[HtmlTargetElement("pems-badge")]
[PemsFacade(UiKeys.Badge)]
public sealed class PemsBadgeTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    /// <summary>neutral, primary, danger, success, warning, info, light or dark (lower case in the page); "none" when the page passes the colour classes in
    /// <c>css</c>.</summary>
    [HtmlAttributeName("tone")] public string Tone { get; set; } = "neutral";
    [HtmlAttributeName("css")] public string? Css { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var inner = (await output.GetChildContentAsync()).GetContent();
        var html = await renderer.RenderAsync<PemsBadge>(new Dictionary<string, object?>
        {
            [nameof(PemsBadge.Options)] = new BadgeOptions
            {
                Label = "",
                Tone = Tone.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : Enum.Parse<Tone>(Tone, ignoreCase: true),
                Css = Css,
                Attributes = BlockTagHelper.PageAttributes(output)
            },
            [nameof(PemsBadge.ChildContent)] = BlockTagHelper.Markup(inner)
        });
        output.Attributes.Clear();
        BlockTagHelper.Replace(output, html);
    }
}
