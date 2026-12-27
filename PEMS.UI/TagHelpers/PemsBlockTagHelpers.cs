using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>Shared helpers of the small-block facades: the page-markup slot and the attributes the page wrote.</summary>
internal static class BlockTagHelper
{
    public static RenderFragment Markup(string html) => b => b.AddMarkupContent(0, html);

    /// <summary>The attributes the page wrote on the tag except <paramref name="except"/> (the facade handles those), values decoded because the component
    /// encodes them again.</summary>
    public static IReadOnlyDictionary<string, object>? PageAttributes(TagHelperOutput output, params string[] except)
    {
        var rest = output.Attributes.Where(a => !except.Contains(a.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (rest.Count == 0) return null;
        var map = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var a in rest) map[a.Name] = (object)System.Net.WebUtility.HtmlDecode(a.Value switch
        {
            null => "",
            Microsoft.AspNetCore.Html.IHtmlContent html => ToHtml(html),
            _ => a.Value.ToString() ?? ""
        });
        return map;
    }

    /// <summary>The class the page wrote on the tag (kept after the component's classes), or null.</summary>
    public static string? PageClass(TagHelperOutput output) => output.Attributes.TryGetAttribute("class", out var c) ? c.Value?.ToString() : null;

    private static string ToHtml(Microsoft.AspNetCore.Html.IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        return writer.ToString();
    }

    public static void Replace(TagHelperOutput output, string html)
    {
        output.TagName = null;
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Content.SetHtmlContent(html.Trim());
    }
}

/// <summary>MVC facade for <see cref="PemsCard"/>: <c>&lt;pems-card css="shadow-sm border-0 h-100"&gt;card-body markup&lt;/pems-card&gt;</c>.</summary>
[HtmlTargetElement("pems-card")]
[PemsFacade(UiKeys.Card)]
public sealed class PemsCardTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("css")] public string? Css { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var inner = (await output.GetChildContentAsync()).GetContent();
        BlockTagHelper.Replace(output, await renderer.RenderAsync<PemsCard>(new Dictionary<string, object?>
        {
            [nameof(PemsCard.Options)] = new CardOptions { Css = Css },
            [nameof(PemsCard.ChildContent)] = BlockTagHelper.Markup(inner)
        }));
    }
}
