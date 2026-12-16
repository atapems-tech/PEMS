using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Components;
using PEMS.UI.Manifest;

namespace PEMS.UI.Tests;

/// <summary>Batch 5: <c>content-blocks</c> renders a text page from a definition: both languages, escaped text, and only links of this site.</summary>
public sealed class ContentBlocksTests
{
    private static string Render(ContentBlocksOptions options, string culture = "en")
        => UiTestRenderer.Instance.RenderAsync("content-blocks", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo(culture)).GetAwaiter().GetResult();

    private static ContentBlocksOptions Sample()
        => System.Text.Json.JsonSerializer.Deserialize<ContentBlocksOptions>(ComponentSamples.Get("content-blocks")!.ToJsonString(), PEMS.UI.Abstractions.PemsJson.Options)!;

    [Fact]
    public void The_sample_renders_every_block_in_both_languages()
    {
        var en = Render(Sample());
        var fa = System.Net.WebUtility.HtmlDecode(Render(Sample(), "fa"));
        Assert.Contains("<h2 class=\"h3 mb-3\">Notes</h2>", en);
        Assert.Contains("alert alert-warning", en);
        Assert.Contains("<li>Second</li>", en);
        Assert.Contains("<a class=\"link-primary\" href=\"/Help\">Help</a>", en);
        Assert.Contains("<hr", en);
        Assert.Contains("یادداشت‌ها", fa);
        Assert.Contains("<li>دوم</li>", fa);
    }

    [Fact]
    public void Text_is_escaped_and_a_link_off_this_site_is_dropped()
    {
        var options = new ContentBlocksOptions
        {
            Blocks =
            [
                new ContentBlock { Type = "text", Text = PEMS.UI.Abstractions.TranslatableText.Literal("<script>alert(1)</script>") },
                new ContentBlock { Type = "link", Href = "https://evil.example/x", Text = PEMS.UI.Abstractions.TranslatableText.Literal("Out") },
                new ContentBlock { Type = "link", Href = "//evil.example/x", Text = PEMS.UI.Abstractions.TranslatableText.Literal("Out2") },
            ],
        };
        var html = Render(options);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("evil.example", html);
    }

    [Fact]
    public void Cards_show_icon_title_text_and_a_link_and_an_unsafe_icon_or_link_is_dropped()
    {
        var options = new ContentBlocksOptions
        {
            Blocks =
            [
                new ContentBlock
                {
                    Type = "cards", Columns = 4,
                    Cards =
                    [
                        new ContentCard { Icon = "bi-people", Title = PEMS.UI.Abstractions.TranslatableText.Literal("Users"), Text = PEMS.UI.Abstractions.TranslatableText.Literal("Create logins."), Links = [new ContentLink { Href = "/Admin/Users" }] },
                        new ContentCard { Icon = "x\" onclick=\"1", Title = PEMS.UI.Abstractions.TranslatableText.Literal("Bad"), Links = [new ContentLink { Href = "javascript:alert(1)" }] },
                    ],
                },
            ],
        };
        var html = Render(options);
        Assert.Contains("col-md-3 col-sm-6", html);
        Assert.Contains("bi bi-people fs-4 text-muted", html);
        Assert.Contains("<a class=\"btn btn-sm btn-outline-primary\" href=\"/Admin/Users\">Open</a>", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("onclick", html);
    }

    [Fact]
    public void No_blocks_shows_the_empty_text()
        => Assert.Contains("Nothing to show", Render(new ContentBlocksOptions()));
    [Fact]
    public void A_card_link_with_a_tab_selects_that_tab_of_the_page_and_a_bad_tab_key_is_ignored()
    {
        // R2 of the Typed Baseline: the "View all" of a summary card opens its tab
        ContentBlocksOptions Cards(string? tab, string? href) => new()
        {
            Blocks = [new ContentBlock { Type = "cards", Cards = [new ContentCard { Title = "Comments", Links = [new ContentLink { Tab = tab, Href = href, Label = "View all" }] }] }]
        };
        Assert.Contains("href=\"#\" data-goto-tab=\"comments\"", Render(Cards("comments", null)));
        var bad = Render(Cards("x\"]", "/p/x"));
        Assert.DoesNotContain("data-goto-tab", bad);
        Assert.Contains("href=\"/p/x\"", bad);
    }

    [Fact]
    public void A_run_of_links_is_tabs_by_default_and_buttons_with_the_buttons_variant()
    {
        // R6 of the Typed Baseline: the quick actions of a report were buttons, the module navigation tabs
        var links = new ContentBlocksOptions { Blocks = [new ContentBlock { Type = "link", Text = "Run", Href = "/p/a" }, new ContentBlock { Type = "link", Text = "Export", Href = "/p/b" }] };
        var tabs = Render(links);
        Assert.Contains("nav nav-tabs", tabs); Assert.DoesNotContain("btn-primary", tabs);
        var buttons = Render(links with { Variant = "buttons" });
        Assert.DoesNotContain("nav-tabs", buttons);
        Assert.Contains("<a class=\"btn btn-sm btn-primary\" href=\"/p/a\">Run</a>", buttons);
        Assert.Contains("<a class=\"btn btn-sm btn-outline-secondary\" href=\"/p/b\">Export</a>", buttons);
        // SCRUM-1024: the root carries the variant (strip and minimal are CSS only); the base variant writes nothing
        Assert.Contains("data-pems-variant=\"buttons\"", buttons);
        Assert.Contains("data-pems-variant=\"strip\"", Render(links with { Variant = "strip" }));
        Assert.DoesNotContain("data-pems-variant", tabs);
        Assert.Equal(tabs, Render(links with { Variant = "default" }));
    }
    private sealed class OnPage(string path) : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; } = new Microsoft.AspNetCore.Http.DefaultHttpContext { Request = { Path = path } };
    }

    [Fact]
    public async Task The_button_of_the_current_page_is_primary_and_the_others_outline()
    {
        // R6: the baseline report switch lit the report on screen, not the first one
        using var provider = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddPemsUi()
            .AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new OnPage("/p/b")).BuildServiceProvider();
        var renderer = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<PEMS.UI.Rendering.IPemsComponentRenderer>(provider.CreateScope().ServiceProvider);
        var links = new ContentBlocksOptions { Variant = "buttons", Blocks = [new ContentBlock { Type = "link", Text = "Correspondence", Href = "/p/a" }, new ContentBlock { Type = "link", Text = "CMMS", Href = "/p/b?x=1" }] };
        var html = await renderer.RenderAsync("content-blocks", new Dictionary<string, object?> { ["Options"] = links }, new System.Globalization.CultureInfo("en"));
        Assert.Contains("<a class=\"btn btn-sm btn-outline-secondary\" href=\"/p/a\">Correspondence</a>", html);
        Assert.Contains("<a class=\"btn btn-sm btn-primary\" href=\"/p/b?x=1\" aria-current=\"page\">CMMS</a>", html);
    }
}
