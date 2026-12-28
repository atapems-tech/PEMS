using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>MVC facade for <see cref="PemsLanguageSwitch"/>: <c>&lt;pems-language-switch label="..." return-url="..." /&gt;</c> writes the language menu of the
/// top bar.</summary>
[HtmlTargetElement("pems-language-switch")]
[PemsFacade(UiKeys.LanguageSwitch)]
public sealed class PemsLanguageSwitchTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("label")] public string? Label { get; set; }
    [HtmlAttributeName("return-url")] public string ReturnUrl { get; set; } = "/";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        BlockTagHelper.Replace(output, await renderer.RenderAsync<PemsLanguageSwitch>(new Dictionary<string, object?>
        {
            [nameof(PemsLanguageSwitch.Options)] = new LanguageSwitchOptions { Variant = "menu", Label = Label, ReturnUrl = ReturnUrl }
        }));
    }
}
