using PEMS.UI.Components;
using Microsoft.Extensions.DependencyInjection;
using PEMS.UI;
using PEMS.UI.Rendering;
using PEMS.Web.Models;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-337 Chart: the <c>chart</c> component is the one chart host (wave C1: the report pages, KPI, letter cartable report
/// and part catalogue reports). The host markup itself is covered by BkChartPagesTests.
/// </summary>
public class ChartComponentTests
{
    private static readonly IPemsComponentRenderer ChartRenderer = new ServiceCollection().AddPemsUi().BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
    private static string ChartMarkup(BkChartSpec? spec) => ChartRenderer.RenderAsync<PemsChart>(new Dictionary<string, object?> { ["Options"] = new ChartOptions { Spec = spec } }).GetAwaiter().GetResult();

    [Fact]
    public void It_WritesOnlyTheHostAndTheAccessibleCopy()
    {
        var html = ChartMarkup(new BkChartSpec { AriaLabel = "Letters", Monthly = true, Labels = ["2026-01"], Series = [new BkSeries("In", [3])] });
        Assert.StartsWith("<div class=\"bk-scope bk-chart min-w-0\" data-bk-chart=", html);
        Assert.Contains("<caption>Letters</caption>", html);
    }

    [Fact]
    public void Gauge_HasAScreenReaderLine_AndNoValueMeansNoLine()
    {
        Assert.Contains("<span class=\"visually-hidden\">PM compliance: 97.5%</span>", ChartMarkup(new BkChartSpec { Kind = "gauge", AriaLabel = "PM compliance", Value = 97.5, Unit = "%" }));
        Assert.DoesNotContain("visually-hidden", ChartMarkup(new BkChartSpec { Kind = "gauge", AriaLabel = "PM compliance", Unit = "%" }));
    }

    [Fact]
    public void AZeroReading_IsAValue_NotAGap()
    {
        var html = ChartMarkup(new BkChartSpec { Kind = "line", Labels = ["2026-04-01T08:30", "2026-04-02T09:05"], Series = [new BkSeries("mm/s", [1.25, 0])] });
        Assert.Contains("<th scope=\"row\">2026-04-01 08:30</th>", html);
        Assert.Contains("<td>0</td>", html);
    }

    [Fact]
    public void A_stored_value_is_drawn_and_told_with_its_word()
    {
        var words = new ServiceCollection().AddPemsUi().AddSingleton<PEMS.UI.Abstractions.IStoredWords>(new UrgentOnly());
        var html = words.BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>().RenderAsync<PemsChart>(
            new Dictionary<string, object?> { ["Options"] = new ChartOptions { Spec = new() { Labels = ["Urgent", "Pump"], Series = [new("n", [1, 2])] } } }).GetAwaiter().GetResult();
        Assert.Contains("[\"Very soon\",\"Pump\"]", System.Net.WebUtility.HtmlDecode(html));
        Assert.Contains("<th scope=\"row\">Very soon</th>", html);
    }

    private sealed class UrgentOnly : PEMS.UI.Abstractions.IStoredWords
    {
        public string? Of(string stored) => stored == "Urgent" ? "Very soon" : null;
    }

    [Theory]
    [InlineData("bar", 21, true)]
    [InlineData("hbar", 20, false)]
    [InlineData("donut", 21, false)]
    public void A_chart_says_when_it_draws_only_the_first_bars(string kind, int bars, bool says)
    {
        var html = ChartMarkup(new BkChartSpec { Kind = kind, Labels = Enumerable.Range(1, bars).Select(i => "b" + i).ToList(), Series = [new BkSeries("n", [1])] });
        Assert.Equal(says, html.Contains("Only the first 20 of 21 rows are shown."));
        var island = File.ReadAllText(Path.Combine(RepoRoot(), "frontend", "dashboards", "src", "islands", "ChartIsland.tsx"));
        Assert.Contains($"const MAX_ROWS = {BkChartSpec.MostBars};", island);
    }

    [Fact]
    public void NoSpec_WritesNothing() => Assert.Equal("", ChartMarkup(null));

    [Fact]
    public void Spec_LivesInTheComponentLibrary_AndThePartialIsGone()
    {
        Assert.Equal("PEMS.UI.Abstractions", typeof(BkChartSpec).Assembly.GetName().Name);
        Assert.False(File.Exists(Path.Combine(RepoRoot(), "PEMS.Web", "Views", "Shared", "_BkChart.cshtml")));
    }

    [Fact]
    public void Island_DrawsTheLineKind_AndZeroReadingsAreNotEmpty()
    {
        var island = File.ReadAllText(Path.Combine(RepoRoot(), "frontend", "dashboards", "src", "islands", "ChartIsland.tsx"));
        Assert.Contains("case \"line\": return <LineView", island);
        Assert.Contains("<LineChart", island);
        Assert.Contains("curve={curveMonotoneX}", island);   // never overshoots between readings
        var spec = File.ReadAllText(Path.Combine(RepoRoot(), "frontend", "dashboards", "src", "islands", "spec.ts"));
        Assert.Contains("\"line\"", spec);
        Assert.Contains("if (spec.kind === \"line\") return spec.labels.length === 0;", spec);
        var bundle = File.ReadAllText(Path.Combine(RepoRoot(), "PEMS.Web", "wwwroot", "dist", "dashboards", "dashboards.js"));
        Assert.Contains("case`line`:", bundle);   // the built (minified) bundle carries it: npm run build in frontend/dashboards
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
