using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>The one component that draws tabs, on a page and in a form.</summary>
public sealed class TabsTests
{
    private static string Render(TabsOptions options) => UiTestRenderer.Html<PemsTabs>(options);

    private static TabsOptions Two(string? open = null) => new()
    {
        Id = "t", Open = open,
        Items = [new TabItem { Key = "a", Label = "First", Icon = "bi-file" }, new TabItem { Key = "b", Label = "Second", HideWhenEmpty = true, ShowCount = true }]
    };

    [Fact]
    public void The_first_tab_is_open_or_the_one_named()
    {
        var html = Render(Two());
        Assert.Contains("id=\"t-tab-a\" class=\"pems-tabs__tab\" data-tab-key=\"a\" aria-controls=\"t-panel-a\" aria-selected=\"true\" tabindex=\"0\"", html);
        Assert.Matches("id=\"t-panel-b\"[^>]* hidden", html);
        Assert.Contains("data-hide-empty=\"1\" data-show-count=\"1\"", html);
        Assert.Matches("id=\"t-panel-a\"[^>]* hidden", Render(Two("b")));
    }

    [Fact]
    public void The_tabs_of_a_form_keep_the_look_of_a_strip()
    {
        var html = Render(Two() with { Variant = "nav", ListCss = "l", PanelsCss = "p" });
        Assert.Contains("<div class=\"nav nav-tabs l\" role=\"tablist\">", html);
        Assert.Contains("class=\"nav-link active\"", html);
        Assert.Contains("<div class=\"p\">", html);
        Assert.DoesNotContain("pems-tabs__", html);
    }
}
