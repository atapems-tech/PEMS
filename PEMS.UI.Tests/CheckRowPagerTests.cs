using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.TagHelpers;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-508: the pager, the content card, the flex row, the tab parts and the text elements write the classes the pages wrote by hand.</summary>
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
    public void A_pager_writes_a_link_per_page_and_marks_the_current_one()
    {
        var html = UiTestRenderer.Html<PemsPager>(new PagerOptions { Current = 2, Total = 3, Href = "/r?page={page}", Size = Size.Small, Css = "mb-0 mt-2" });
        Assert.Contains("<nav>", html);
        Assert.Contains("<ul class=\"pagination pagination-sm mb-0 mt-2\">", html);
        Assert.Contains("<li class=\"page-item\"><a class=\"page-link\" href=\"/r?page=1\">1</a></li>", html);
        Assert.Contains("<li class=\"page-item active\"><a class=\"page-link\" href=\"/r?page=2\">2</a></li>", html);
        Assert.Contains("href=\"/r?page=3\"", html);
    }

    [Fact]
    public void A_content_card_keeps_content_card_first_then_the_page_css_and_can_be_a_section_or_details()
    {
        Assert.Equal("<div class=\"content-card mb-3\">x</div>", Run(new PemsContentCardTagHelper(UiTestRenderer.Instance) { Css = "mb-3" }, "pems-content-card", [], "x"));
        Assert.Equal("<section class=\"content-card\" id=\"p\">x</section>", Run(new PemsContentCardTagHelper(UiTestRenderer.Instance) { As = "section" }, "pems-content-card", [new("id", "p")], "x"));
        Assert.Equal("<details class=\"content-card\">x</details>", Run(new PemsContentCardTagHelper(UiTestRenderer.Instance) { As = "details" }, "pems-content-card", [], "x"));
        Assert.Equal("<div class=\"content-card\">x</div>", Run(new PemsContentCardTagHelper(UiTestRenderer.Instance) { As = "script" }, "pems-content-card", [], "x"));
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
    public void Tab_parts_text_elements_and_stage_diagrams_write_the_bootstrap_classes()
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
        var wf = UiTestRenderer.Html<PemsStageDiagram>(new StageDiagramOptions { Steps = [new("A", "bi-a", StageState.Done, "R"), new("B", "bi-b", StageState.Current), new("C", "bi-c", StageState.Pending), new("D", "bi-d", StageState.Rejected)] });
        Assert.StartsWith("<div class=\"pems-wf-diagram\"><div class=\"pems-wf-step done\"><div class=\"pems-wf-circle\"><i class=\"bi bi-check-lg\"></i></div><div class=\"pems-wf-label\">A</div><div class=\"pems-wf-role\">R</div></div><div class=\"pems-wf-connector done\"></div>", wf);
        Assert.Contains("<div class=\"pems-wf-step current\"><div class=\"pems-wf-circle\"><i class=\"bi bi-b\"></i></div><div class=\"pems-wf-label\">B</div></div><div class=\"pems-wf-connector \"></div>", wf);
        Assert.Contains("<div class=\"pems-wf-step \">", wf);
        Assert.Contains("<div class=\"pems-wf-step rejected\"><div class=\"pems-wf-circle\"><i class=\"bi bi-x-lg\"></i>", wf);
        var wo = UiTestRenderer.Html<PemsStageDiagram>(new StageDiagramOptions { Variant = "wo", Steps = [new("A", "bi-a", StageState.Done), new("B", "bi-b", StageState.Current, "ignored")] });
        Assert.Equal("<div class=\"pems-wo-diagram\"><div class=\"pems-wo-step done\"><div class=\"pems-wo-circle\"><i class=\"bi bi-check-lg\"></i></div><div class=\"pems-wo-label\">A</div></div><div class=\"pems-wo-connector done\"></div><div class=\"pems-wo-step current\"><div class=\"pems-wo-circle\"><i class=\"bi bi-b\"></i></div><div class=\"pems-wo-label\">B</div></div></div>", wo);
        var vs = UiTestRenderer.Html<PemsStageDiagram>(new StageDiagramOptions { Variant = "vs", Steps = [new("A", "bi-a", StageState.Done, "R"), new("B", "bi-b", StageState.Current)] });
        Assert.Equal("<div class=\"vs-tracker\"><div class=\"vs-step vs-step--done\"><div class=\"vs-step__dot\"><i class=\"bi bi-check-lg\" aria-hidden=\"true\"></i></div><div class=\"vs-step__label\">A</div><div class=\"vs-step__meta\">R</div></div><div class=\"vs-step vs-step--current\" aria-current=\"step\"><div class=\"vs-step__dot\"><i class=\"bi bi-b\" aria-hidden=\"true\"></i></div><div class=\"vs-step__label\">B</div><div class=\"vs-step__meta\"></div></div></div>", vs);
        Assert.Equal("<h2>x</h2>", Run(new PemsHeadingTagHelper(UiTestRenderer.Instance), "pems-heading", [], "x"));
        Assert.Equal("<a class=\"text-muted\" href=\"/x\" target=\"_blank\">x</a>", Run(new PemsLinkTagHelper(null!, UiTestRenderer.Instance), "pems-link", [new("class", "text-muted"), new("href", "/x"), new("target", "_blank")], "x"));
        Assert.Equal("<li class=\"nav-item\"><a class=\"nav-link active\" href=\"/x\">x</a></li>", UiTestRenderer.Html<PemsNavLink>(new NavLinkOptions { Active = true, Attributes = new Dictionary<string, object> { ["href"] = "/x" } }, "x"));
        Assert.Equal("<a class=\"nav-link nav-subitem\" href=\"/x\" target=\"_blank\" rel=\"noopener\">x</a>", UiTestRenderer.Html<PemsNavLink>(new NavLinkOptions { Item = false, Sub = true, Attributes = new Dictionary<string, object> { ["href"] = "/x", ["target"] = "_blank", ["rel"] = "noopener" } }, "x"));
        Assert.Equal("<li class=\"nav-item\" role=\"presentation\"><button class=\"nav-link px-3\" id=\"t1\" data-bs-toggle=\"tab\" data-bs-target=\"#tab-b\" type=\"button\">x</button></li>", UiTestRenderer.Html<PemsTab>(new TabOptions { Target = "#tab-b", Css = "px-3", Attributes = new Dictionary<string, object> { ["id"] = "t1" } }, "x"));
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
