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
    public void Progress_writes_track_bar_width_and_progressbar_attributes()
        => Assert.Equal("<div class=\"progress mb-3\" style=\"height:8px;\" role=\"progressbar\" aria-valuenow=\"3\" aria-valuemin=\"0\" aria-valuemax=\"4\"><div class=\"progress-bar bg-success\" style=\"width:75%\"></div></div>",
            UiTestRenderer.Html<PemsProgress>(new ProgressOptions { Value = 3, Max = 4, Tone = Tone.Success, Height = "8px", Css = "mb-3" }));

    [Theory]
    [InlineData(-5, "0")]
    [InlineData(250, "100")]
    public void Progress_clamps_the_width(double value, string width)
        => Assert.Contains($"width:{width}%", UiTestRenderer.Html<PemsProgress>(new ProgressOptions { Value = value }));

    [Theory]
    [InlineData(Size.Small, Tone.Neutral, false, "spinner-border spinner-border-sm text-secondary")]
    [InlineData(Size.Medium, null, false, "spinner-border")]
    [InlineData(Size.Small, Tone.Primary, true, "spinner-grow spinner-grow-sm text-primary")]
    public void Spinner_writes_the_spinner_classes(Size size, Tone? tone, bool grow, string expected)
        => Assert.Equal($"<div class=\"{expected}\" role=\"status\" aria-hidden=\"true\"></div>",
            UiTestRenderer.Html<PemsSpinner>(new SpinnerOptions { Size = size, Tone = tone, Grow = grow }));

    [Fact]
    public void Offcanvas_frame_writes_the_panel_with_the_page_markup()
        => Assert.Equal("<div id=\"lxMenu\" class=\"offcanvas offcanvas-start\" tabindex=\"-1\" aria-labelledby=\"lxMenuTitle\"><div class=\"offcanvas-header\">h</div></div>",
            UiTestRenderer.Html<PemsDrawer>(new DrawerOptions
            {
                Id = "lxMenu", Title = "", CloseLabel = "", Frame = true, Side = DrawerSide.Start,
                Attributes = new Dictionary<string, object> { ["tabindex"] = "-1", ["aria-labelledby"] = "lxMenuTitle" }
            }, "<div class=\"offcanvas-header\">h</div>"));

    [Fact]
    public void Spinner_keeps_its_id_label_and_extra_classes()
        => Assert.Equal("<div class=\"spinner-border spinner-border-sm text-secondary d-none\" role=\"status\" aria-hidden=\"true\" id=\"permBusy\" aria-label=\"Saving\"></div>",
            UiTestRenderer.Html<PemsSpinner>(new SpinnerOptions { Size = Size.Small, Tone = Tone.Neutral, Css = "d-none", Attributes = new Dictionary<string, object> { ["id"] = "permBusy", ["aria-label"] = "Saving" } }));

    [Fact]
    public void A_stacked_progress_writes_the_extra_bars_after_the_main_one()
    {
        var html = UiTestRenderer.Html<PemsProgress>(new ProgressOptions
        {
            Value = 50, Tone = Tone.Success, Height = "8px", Segments = [new ProgressSegment(20, Tone.Neutral), new ProgressSegment(30, Tone.Danger)]
        });
        Assert.Contains("progress-bar bg-success\" style=\"width:50%", html);
        Assert.Contains("progress-bar bg-secondary\" style=\"width:20%", html);
        Assert.Contains("progress-bar bg-danger\" style=\"width:30%", html);
    }
}
