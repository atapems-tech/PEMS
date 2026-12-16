using System.Globalization;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1010: the layered diagram: boxes in labelled layers with arrows between them, drawn on the server as SVG, mirrored right to left, with a text list of the boxes and links.</summary>
public sealed class LayeredDiagramTests
{
    private static string Render(LayeredDiagramOptions options, string culture = "en")
        => System.Net.WebUtility.HtmlDecode(UiTestRenderer.Instance.RenderAsync("layered-diagram", new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo(culture)).GetAwaiter().GetResult());

    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static LayeredDiagramOptions Map() => new()
    {
        Id = "map",
        Layers = [new() { Key = "financial", Title = T("Financial", "مالی") }, new() { Key = "customer", Title = T("Customer", "مشتری") }, new() { Key = "process", Title = T("Internal process", "فرایند داخلی") }, new() { Key = "learning", Title = T("Learning and growth", "یادگیری و رشد") }],
        Nodes =
        [
            new() { Id = "1", Layer = "financial", Label = "Grow revenue", Tone = "success", Url = "/p/objective?id=1" },
            new() { Id = "2", Layer = "customer", Label = "Keep customers", Tone = "warning" },
            new() { Id = "3", Layer = "process", Label = "Shorten delivery" },
            new() { Id = "4", Layer = "process", Label = "Improve quality", Tone = "red; x" },
            new() { Id = "5", Layer = "learning", Label = "Train the teams" },
            new() { Id = "6", Layer = "nowhere", Label = "Lost box" },
        ],
        Links = [new() { From = "5", To = "3" }, new() { From = "3", To = "2", Label = "faster" }, new() { From = "2", To = "1" }, new() { From = "3", To = "4" }, new() { From = "4", To = "99" }],
    };

    [Fact]
    public void Four_layers_of_boxes_with_arrows_between_them()
    {
        var html = Render(Map());
        Assert.Contains("<svg class=\"pems-ld__svg\"", html);
        Assert.Equal(4, Regex.Matches(html, "class=\"pems-ld__layer-title\"").Count);
        Assert.Equal(5, Regex.Matches(html, "<g class=\"pems-ld__node").Count);         // the box of an unknown layer is left out
        Assert.Equal(4, Regex.Matches(html, "<g class=\"pems-ld__link\"").Count);        // the link to a missing box is left out
        Assert.Contains("pems-ld__node--success", html);
        Assert.DoesNotContain("red; x", html);                                            // only theme tones
        Assert.Contains("href=\"/p/objective?id=1\"", html);
        Assert.Contains(">faster</text>", html);
        Assert.Contains("marker-end=\"url(#map-arrow)\"", html);
    }

    [Fact]
    public void A_screen_reader_and_print_get_the_boxes_and_their_links_as_a_list()
    {
        var html = Render(Map());
        Assert.Contains("<figcaption class=\"pems-ld__list", html);
        Assert.Contains("Shorten delivery", html);
        Assert.Matches("Shorten delivery\\s*: leads to Keep customers \\(faster\\), Improve quality", html);
    }

    [Fact]
    public void Right_to_left_mirrors_the_diagram_and_the_titles_follow_the_reader()
    {
        var ltr = LayeredDiagramLayout.Compute(Map(), rtl: false);
        var rtl = LayeredDiagramLayout.Compute(Map(), rtl: true);
        Assert.Equal(LayeredDiagramLayout.Width - ltr.Boxes[0].X, rtl.Boxes[0].X, 3);
        Assert.Equal(ltr.Boxes[0].Y, rtl.Boxes[0].Y, 3);
        var fa = Render(Map(), "fa");
        Assert.Contains("direction=\"rtl\"", fa);
        Assert.Contains("یادگیری و رشد", fa);
    }

    [Fact]
    public void An_arrow_goes_up_from_the_top_of_a_box_and_sideways_within_a_layer()
    {
        var d = LayeredDiagramLayout.Compute(Map(), rtl: false);
        var learning = d.Boxes.Single(b => b.Node.Id == "5");
        var up = d.Links.Single(l => l.Link.From == "5");
        Assert.StartsWith($"M {LayeredDiagramLayout.N(learning.X)} {LayeredDiagramLayout.N(learning.Y - learning.Height / 2)}", up.Path, StringComparison.Ordinal);
        var side = d.Links.Single(l => l.Link.From == "3" && l.Link.To == "4");
        var from = d.Boxes.Single(b => b.Node.Id == "3");
        Assert.StartsWith($"M {LayeredDiagramLayout.N(from.X + from.Width / 2)} {LayeredDiagramLayout.N(from.Y)}", side.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_label_wraps_in_at_most_three_lines()
    {
        var lines = LayeredDiagramLayout.Wrap("Increase the share of preventive maintenance in every unit of the plant within two years", 180);
        Assert.Equal(3, lines.Count);
        Assert.EndsWith("…", lines[^1], StringComparison.Ordinal);
        Assert.All(lines, l => Assert.True(l.Length <= 24));
    }

    [Fact]
    public void Without_boxes_the_empty_state_shows()
        => Assert.Contains("pems-state--empty", Render(Map() with { Nodes = [] }));
}
