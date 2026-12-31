using System.Text.Json;
using System.Text.Json.Nodes;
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
        Assert.Contains("<a class=\"link-primary\" href=\"/more\">More</a>", en);
        Assert.Contains("<hr", en);
        Assert.Contains("یادداشت‌ها", fa);
        Assert.Contains("<li>دوم</li>", fa);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    /// <summary>Every content-blocks part of the shipped definitions: the name of its file and its blocks.</summary>
    private static IEnumerable<(string FileName, JsonArray Blocks)> Shipped()
    {
        var root = Path.Combine(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..")), "PEMS.Persistence", "Definitions", "System");
        return Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories)
            .SelectMany(path => BlocksIn(JsonNode.Parse(File.ReadAllText(path))).Select(blocks => (Path.GetFileName(path), blocks)));
    }

    private static IEnumerable<JsonArray> BlocksIn(JsonNode? node)
    {
        if (node is JsonArray items) return items.SelectMany(i => BlocksIn(i));
        if (node is not JsonObject part) return [];
        var below = part.SelectMany(p => BlocksIn(p.Value));
        return part["component"] is JsonValue component && component.TryGetValue<string>(out var key) && key == "content-blocks" && part["inputs"] is JsonObject inputs && inputs["blocks"] is JsonArray blocks
            ? below.Prepend(blocks) : below;
    }

    /// <summary>Whether the component draws a block of the type: one it does not know leaves no trace, so it renders like a type that cannot exist.</summary>
    private static bool Draws(string type)
    {
        string Drawn(string t) => Render(new ContentBlocksOptions
        {
            Blocks = [new ContentBlock { Type = t, Text = "x", Items = ["x"], Href = "/p/x", Command = "back", Cards = [new ContentCard { Title = "x" }] }],
        });
        return Drawn(type) != Drawn("no such type");
    }

    [Fact]
    public void Every_block_type_a_shipped_definition_uses_is_one_the_component_draws()
    {
        // SCRUM-902: twelve bodies had the type "paragraph", which the component does not know, so their text was missing without an error
        Assert.True(Draws("text"));
        Assert.False(Draws("paragraph"));

        var used = Shipped().SelectMany(s => s.Blocks.Select(b => (s.FileName, b.Deserialize<ContentBlock>(PEMS.UI.Abstractions.PemsJson.Options)!.Type))).Distinct().ToList();
        Assert.Contains(used, u => u.Type == "text");
        var known = used.Select(u => u.Type).Distinct().Where(Draws).ToHashSet();
        Assert.Empty(used.Where(u => !known.Contains(u.Type)));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fa")]
    public void The_work_center_guide_shows_each_body_after_its_heading_and_then_its_links(string culture)
    {
        var blocks = Assert.Single(Shipped(), s => s.FileName == "production.work-center.json").Blocks;
        var options = new JsonObject { ["blocks"] = blocks.DeepClone() }.Deserialize<ContentBlocksOptions>(PEMS.UI.Abstractions.PemsJson.Options)!;
        Assert.Equal(new[] { "heading", "text", "heading", "text", "heading", "text", "link", "link" }, options.Blocks.Select(b => b.Type).ToArray());

        var html = System.Net.WebUtility.HtmlDecode(Render(options, culture));
        var from = 0;
        foreach (var block in blocks)
        {
            var text = (string)block!["text"]![culture]!;
            var at = html.IndexOf(text, from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"Missing, or before the block above it: {text}");
            from = at + text.Length;
        }
        Assert.Contains("href=\"/p/production-work-centers\"", html);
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

    [Theory]
    [InlineData(null, 1)]
    [InlineData(null, 2)]
    [InlineData("buttons", 2)]
    public void A_denied_link_has_no_address_and_says_why_in_words(string? variant, int links)   // SCRUM-1469
    {
        var denied = new ContentBlock { Href = "/f/complete", Text = "Complete", DeniedReason = "No output is recorded." };
        var html = Render(new ContentBlocksOptions { Variant = variant, Blocks = new[] { denied, new ContentBlock { Href = "/f/cancel", Text = "Cancel" } }.Take(links).ToList() });

        Assert.DoesNotContain("/f/complete", html);
        Assert.Matches("<a class=\"[^\"]*disabled\" role=\"link\" aria-disabled=\"true\" tabindex=\"0\" title=\"No output is recorded.\">Complete</a>", html);
        Assert.Contains("Complete: No output is recorded.</p>", html);
        if (variant is not null) Assert.Contains("<a class=\"btn btn-sm btn-primary\" href=\"/f/cancel\">Cancel</a>", html);   // the first link that can be used stands out
    }

    private sealed class OnPage(string path) : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; } = new Microsoft.AspNetCore.Http.DefaultHttpContext { Request = { Path = path } };
    }

    [Theory]
    [InlineData("""{ "href": "/p/a", "text": "Open" }""", "link")]
    [InlineData("""{ "level": 6, "text": "Costs" }""", "heading")]
    [InlineData("""{ "text": "A note" }""", "text")]
    [InlineData("""{ "type": "alert", "href": "/p/a", "level": 2 }""", "alert")]
    public void A_block_without_a_type_is_what_it_holds(string json, string type)   // SCRUM-1446
        => Assert.Equal(type, JsonSerializer.Deserialize<ContentBlock>(json, PEMS.UI.Abstractions.PemsJson.Options)!.Type);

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
