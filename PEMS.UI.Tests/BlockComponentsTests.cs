using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.TagHelpers;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-53 / #31: card, progress, spinner and drawer frame write the Bootstrap markup the pages wrote by hand.</summary>
public sealed class BlockComponentsTests
{
    private static async Task<string> Run(TagHelper helper, string tag, string inner)
    {
        var output = new TagHelperOutput(tag, [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent().SetHtmlContent(inner)));
        await helper.ProcessAsync(new TagHelperContext(tag, [], new Dictionary<object, object>(), "t"), output);
        using var writer = new StringWriter();
        output.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    [Fact]
    public async Task Card_writes_the_card_box_with_the_page_classes()
        => Assert.Equal("<div class=\"card shadow-sm border-0 h-100\"><div class=\"card-body\">x</div></div>",
            await Run(new PemsCardTagHelper(UiTestRenderer.Instance) { Css = "shadow-sm border-0 h-100" }, "pems-card", "<div class=\"card-body\">x</div>"));

    [Fact]
    public void Offcanvas_frame_writes_the_panel_with_the_page_markup()
        => Assert.Equal("<div id=\"lxMenu\" class=\"offcanvas offcanvas-start\" tabindex=\"-1\" aria-labelledby=\"lxMenuTitle\"><div class=\"offcanvas-header\">h</div></div>",
            UiTestRenderer.Html<PemsDrawer>(new DrawerOptions
            {
                Id = "lxMenu", Title = "", CloseLabel = "", Frame = true, Side = DrawerSide.Start,
                Attributes = new Dictionary<string, object> { ["tabindex"] = "-1", ["aria-labelledby"] = "lxMenuTitle" }
            }, "<div class=\"offcanvas-header\">h</div>"));
}
