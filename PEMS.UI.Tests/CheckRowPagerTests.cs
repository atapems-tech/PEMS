using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.TagHelpers;

namespace PEMS.UI.Tests;

/// <summary>The content card, the flex row, the tab parts and the text elements write the classes the pages wrote by hand.</summary>
public sealed class CheckRowPagerTests
{
    private static string Run(TagHelper helper, string tag, TagHelperAttributeList attributes, string inner = "")
    {
        var context = new TagHelperContext(tag, new TagHelperAttributeList(), new Dictionary<object, object>(), "c");
        var output = new TagHelperOutput(tag, attributes, (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent().SetHtmlContent(inner)));
        output.Content.SetHtmlContent(inner);
        helper.ProcessAsync(context, output).GetAwaiter().GetResult();
        using var writer = new StringWriter();
        output.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    [Fact]
    public void A_content_card_keeps_content_card_first_then_the_page_css_and_can_be_a_section_or_details()
    {
        static string Card(ContentCardOptions options) => UiTestRenderer.Html<PemsContentCard>(options, "x");
        Assert.Equal("<div class=\"content-card mb-3\">x</div>", Card(new() { Css = "mb-3" }));
        Assert.Equal("<section class=\"content-card\" id=\"p\">x</section>", Card(new() { As = "section", Attributes = new Dictionary<string, object> { ["id"] = "p" } }));
        Assert.Equal("<details class=\"content-card\">x</details>", Card(new() { As = "details" }));
        Assert.Equal("<div class=\"content-card\">x</div>", Card(new() { As = "script" }));
    }

    [Fact]
    public void A_flex_container_writes_the_utility_classes_in_a_fixed_order_and_the_element_asked_for()
    {
        Assert.Equal("<div class=\"d-flex flex-wrap justify-content-between align-items-center gap-2 mb-3\">x</div>",
            Run(new PemsFlexTagHelper(UiTestRenderer.Instance) { Justify = "between", Align = "center", Wrap = true, Gap = "2", Css = "mb-3" }, "pems-flex", [], "x"));
        Assert.Equal("<div class=\"d-flex flex-column gap-1\">x</div>", Run(new PemsFlexTagHelper(UiTestRenderer.Instance) { Dir = "column", Gap = "1" }, "pems-flex", [], "x"));
        Assert.Equal("<li class=\"d-inline-flex py-1\">x</li>", Run(new PemsFlexTagHelper(UiTestRenderer.Instance) { As = "li", Inline = true, Css = "py-1" }, "pems-flex", [], "x"));
        Assert.Equal("<h6 class=\"d-flex align-items-center mb-0\">x</h6>", Run(new PemsFlexTagHelper(UiTestRenderer.Instance) { As = "h6", Align = "center", Css = "mb-0" }, "pems-flex", [], "x"));
        Assert.Equal("<div class=\"d-flex\">x</div>", Run(new PemsFlexTagHelper(UiTestRenderer.Instance) { As = "script" }, "pems-flex", [], "x"));
    }

    [Fact]
    public void Tab_parts_and_text_elements_write_the_bootstrap_classes()
    {
        Assert.Equal("<div class=\"tab-content pt-3\">x</div>", UiTestRenderer.Html<PemsTabContent>(new TabContentOptions { Css = "pt-3" }, "x"));
        Assert.Equal("<div class=\"tab-pane fade show active\" id=\"a\">x</div>", UiTestRenderer.Html<PemsTabPane>(new TabPaneOptions { Fade = true, Active = true, Attributes = new Dictionary<string, object> { ["id"] = "a" } }, "x"));
        Assert.Equal("<div class=\"tab-pane active\">x</div>", UiTestRenderer.Html<PemsTabPane>(new TabPaneOptions { Active = true }, "x"));
        Assert.Equal("<div class=\"tab-pane fade\">x</div>", UiTestRenderer.Html<PemsTabPane>(new TabPaneOptions { Fade = true }, "x"));
        Assert.Equal("<li class=\"nav-item\" role=\"presentation\"><button class=\"nav-link active\" data-bs-toggle=\"tab\" data-bs-target=\"#tab-a\" type=\"button\">x</button></li>", UiTestRenderer.Html<PemsTab>(new TabOptions { Target = "tab-a", Active = true }, "x"));
        Assert.Equal("<h6 class=\"mb-3\" id=\"t\">x</h6>", Run(new PemsHeadingTagHelper(UiTestRenderer.Instance) { Level = 6 }, "pems-heading", [new("class", "mb-3"), new("id", "t")], "x"));
        Assert.Equal("<p class=\"small\">x</p>", Run(new PemsTextTagHelper(UiTestRenderer.Instance), "pems-text", [new("class", "small")], "x"));
        Assert.Equal("<li class=\"a\">x</li>", Run(new PemsBulletTagHelper(UiTestRenderer.Instance), "pems-bullet", [new("class", "a")], "x"));
        Assert.StartsWith("<hr class=\"my-3\"", Run(new PemsDividerTagHelper(UiTestRenderer.Instance), "pems-divider", [new("class", "my-3")]));
    }

    [Fact]
    public async Task A_form_frame_keeps_the_page_attributes_and_content_and_has_no_empty_class()
    {
        var withClass = await UiTestRenderer.Instance.RenderAsync<PemsFormFrame>(new Dictionary<string, object?>
        {
            [nameof(PemsFormFrame.Options)] = new FormFrameOptions { Css = "row g-2", Attributes = new Dictionary<string, object> { ["action"] = "/x/save", ["method"] = "post", ["id"] = "f1" } },
            [nameof(PemsFormFrame.ChildContent)] = (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddMarkupContent(0, "<input name=\"a\" />"))
        });
        Assert.Contains("<form", withClass);
        Assert.Contains("class=\"row g-2\"", withClass);
        Assert.Contains("action=\"/x/save\"", withClass);
        Assert.Contains("id=\"f1\"", withClass);
        Assert.Contains("<input name=\"a\" /></form>", withClass);
        var plain = await UiTestRenderer.Instance.RenderAsync<PemsFormFrame>(new Dictionary<string, object?> { [nameof(PemsFormFrame.Options)] = new FormFrameOptions() });
        Assert.DoesNotContain("class=", plain);
    }

    [Fact]
    public async Task A_plain_button_writes_only_the_page_classes_and_attributes()
    {
        var tab = await UiTestRenderer.Instance.RenderAsync<PemsButtonFrame>(new Dictionary<string, object?>
        {
            [nameof(PemsButtonFrame.Options)] = new ButtonFrameOptions { Plain = true, Css = "nav-link active", Attributes = new Dictionary<string, object> { ["type"] = "button", ["data-bs-toggle"] = "tab" } },
            [nameof(PemsButtonFrame.ChildContent)] = (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddContent(0, "Info"))
        });
        Assert.Contains("<button class=\"nav-link active\" type=\"button\" data-bs-toggle=\"tab\">Info</button>", tab);
        Assert.DoesNotContain("btn", tab);
        var bare = await UiTestRenderer.Instance.RenderAsync<PemsButtonFrame>(new Dictionary<string, object?> { [nameof(PemsButtonFrame.Options)] = new ButtonFrameOptions { Plain = true, Disabled = true } });
        Assert.DoesNotContain("class=", bare);
        Assert.Contains("disabled", bare);
    }
}
