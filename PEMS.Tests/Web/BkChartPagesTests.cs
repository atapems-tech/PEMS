using Microsoft.Extensions.DependencyInjection;
using PEMS.UI;
using PEMS.UI.Components;
using PEMS.UI.Rendering;
using System.Text.Json;
using System.Text.RegularExpressions;
using PEMS.Application.DTOs;
using PEMS.Tests.TestSupport;
using PEMS.Web.Models;

namespace PEMS.Tests.Web;

/// <summary>نمودارهای Bklit در صفحه‌های گزارش و KPI نگهداری/هزینه: توصیف نمودار (BkChartSpec)، Partial میزبان، رندر واقعی صفحه‌ها و نبودِ Chart.js.</summary>
public class BkChartPagesTests
{
    private static readonly IPemsComponentRenderer ChartRenderer = new ServiceCollection().AddPemsUi().BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
    private static string ChartMarkup(BkChartSpec spec) => ChartRenderer.RenderAsync<PemsChart>(new Dictionary<string, object?> { ["Options"] = new ChartOptions { Spec = spec } }).GetAwaiter().GetResult();

    private static string RepoRoot()
    {
        var env = Environment.GetEnvironmentVariable("PEMS_REPO_ROOT");
        if (!string.IsNullOrEmpty(env)) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(Path.Combine(dir.FullName, "PEMS.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found; set PEMS_REPO_ROOT");
    }

    private static string Read(params string[] parts) => System.IO.File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

    private static List<JsonElement> Specs(string html)
        => Regex.Matches(html, "data-bk-chart=\"([^\"]*)\"").Select(m => JsonDocument.Parse(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).RootElement.Clone()).ToList();

    // ------------------------------------------------------------------ spec + partial

    [Fact]
    public void TheSpec_SerializesCamelCase_WithoutNulls()
    {
        var spec = new BkChartSpec { AriaLabel = "Letters", EmptyText = "none", Monthly = true, Labels = ["2026-01", "2026-02"],
            Series = [new BkSeries("Incoming", [3, 5], BkChartSpec.Positive), new BkSeries("Outgoing", [1, 0])] };

        var json = JsonDocument.Parse(spec.ToJson()).RootElement;

        Assert.Equal("bar", json.GetProperty("kind").GetString());
        Assert.True(json.GetProperty("monthly").GetBoolean());
        Assert.Equal(new[] { "2026-01", "2026-02" }, json.GetProperty("labels").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(new[] { 3.0, 5.0 }, json.GetProperty("series")[0].GetProperty("values").EnumerateArray().Select(x => x.GetDouble()));
        Assert.False(json.TryGetProperty("value", out _));        // nulls are omitted
        Assert.False(json.GetProperty("series")[1].TryGetProperty("color", out _));
    }

    [Fact]
    public void Gauge_HasAValueOrNone_AndDonutCarriesItsColors()
    {
        Assert.Equal(97.5, JsonDocument.Parse(new BkChartSpec { Kind = "gauge", Value = 97.5 }.ToJson()).RootElement.GetProperty("value").GetDouble());
        Assert.False(JsonDocument.Parse(new BkChartSpec { Kind = "gauge" }.ToJson()).RootElement.TryGetProperty("value", out _));

        var donut = JsonDocument.Parse(new BkChartSpec { Kind = "donut", Labels = ["A", "B"], Colors = ["red", "blue"] }.ToJson()).RootElement;
        Assert.Equal(new[] { "red", "blue" }, donut.GetProperty("colors").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public void TagHelper_RendersTheHost_WithEncodedJson_AndAnAccessibleTable()
    {
        var spec = new BkChartSpec { Kind = "hbar", AriaLabel = "Docs by <b>discipline</b>", Labels = ["Mech & Elec", "\"Quoted\""], Series = [new BkSeries("Docs", [4, 2])] };

        var html = ChartMarkup(spec);

        Assert.Contains("class=\"bk-scope bk-chart", html);
        Assert.DoesNotContain("<b>discipline</b>", html);
        var parsed = Specs(html).Single();
        Assert.Equal("Mech & Elec", parsed.GetProperty("labels")[0].GetString());
        Assert.Equal("\"Quoted\"", parsed.GetProperty("labels")[1].GetString());   // attribute-encoded, round-trips intact
        Assert.Contains("<table class=\"visually-hidden\">", html);
        Assert.Contains("<th scope=\"row\">Mech &amp; Elec</th>", html);
        Assert.Contains("<td>4</td>", html);
    }

    [Fact]
    public void TheFrontendIslandCode_ReadsEveryKind()
    {
        var island = Read("frontend", "dashboards", "src", "islands", "ChartIsland.tsx");
        foreach (var kind in new[] { "bar", "hbar", "gauge", "donut", "line" })
            Assert.Contains($"case \"{kind}\"", island);
    }
}
