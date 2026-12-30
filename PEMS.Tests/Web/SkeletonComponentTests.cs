using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Tests.TestSupport;
using PEMS.UI;
using PEMS.UI.Rendering;
using PEMS.UI.TagHelpers;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-337 Skeleton: the placeholder markup of the <c>skeleton</c> component.
/// </summary>
public class SkeletonComponentTests
{
    private static readonly IPemsComponentRenderer Renderer = new ServiceCollection().AddPemsUi().BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();

    [Fact]
    public void Markup_IsABusyStatusRegion_WithTheLabelForScreenReaders()
    {
        var html = PemsSkeletonMarkup.Build("text", label: "Loading...");
        Assert.StartsWith("<div class=\"pems-skeleton pems-skeleton--text\" role=\"status\" aria-busy=\"true\" aria-live=\"polite\">", html);
        Assert.Contains("<span class=\"visually-hidden\">Loading...</span>", html);
        Assert.Equal(3, Regex.Matches(html, "class=\"pems-skeleton__line").Count);
        Assert.Contains("pems-skeleton__line pems-skeleton__line--short", html);   // the last line is shorter
        Assert.Equal(3, Regex.Matches(html, "aria-hidden=\"true\"").Count);
    }

    [Theory]
    [InlineData("title", 1)]
    [InlineData("card", 4)]
    [InlineData("kpi", 3)]
    [InlineData("form", 10)]
    [InlineData("unknown", 3)]
    public void Kinds_HaveTheirBars(string kind, int bars) =>
        Assert.Equal(bars, Regex.Matches(PemsSkeletonMarkup.Build(kind), "class=\"pems-skeleton__line").Count);

    [Fact]
    public void Table_HasRowsOfCells_AndCountsAreClamped()
    {
        var html = PemsSkeletonMarkup.Build("table", rows: 2, cols: 3);
        Assert.Equal(2, Regex.Matches(html, "pems-skeleton__row").Count);
        Assert.Equal(6, Regex.Matches(html, "pems-skeleton__line").Count);
        Assert.Equal(30, Regex.Matches(PemsSkeletonMarkup.Build("table", rows: 500, cols: 1), "pems-skeleton__row").Count);
    }

    [Fact]
    public void Label_IsEncoded() =>
        Assert.Contains("<span class=\"visually-hidden\">a &lt;b&gt;</span>", PemsSkeletonMarkup.Build("text", label: "a <b>"));

    [Fact]
    public async Task Component_WritesTheMarkup_AndKeepsItsId()
        => Assert.StartsWith("<div id=\"kpiWait\" class=\"pems-skeleton pems-skeleton--kpi\"", (await Renderer.RenderAsync("skeleton",
            new Dictionary<string, object?> { ["Kind"] = "kpi", ["Label"] = (PEMS.UI.Abstractions.TranslatableText)"Loading", ["Id"] = "kpiWait" })).Trim());

    [Fact]
    public void Styles_LiveInTheComponentFile()
    {
        var ui = StyleSheets.Text("pems-ui.css");
        Assert.Contains(".pems-skeleton__row {", ui);
        Assert.Matches(@"prefers-reduced-motion: no-preference\)\s*\{\s*\.pems-skeleton__line", ui);
    }

    // B12 (SCRUM-1172): the help drawer starting with the card skeleton is tested on the context-drawer component (PEMS.UI.Tests/ContextComponentTests).

    // B12 (SCRUM-1178): the wave S2 panels (cartable, part catalogue and its duplicate check) were per-screen scripts no page loaded; they are deleted.
}
