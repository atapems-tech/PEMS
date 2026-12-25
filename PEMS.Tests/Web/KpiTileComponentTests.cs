using Microsoft.Extensions.DependencyInjection;
using PEMS.UI;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-337 KpiTile: one number with its label (the <c>kpi-tile</c> component) in the kpi-card markup.
/// </summary>
public class KpiTileComponentTests
{
    private static readonly IPemsComponentRenderer Renderer = new ServiceCollection().AddPemsUi().BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();

    private static async Task<string> Run(KpiTileOptions options)
        => (await Renderer.RenderAsync<PemsKpiTile>(new Dictionary<string, object?> { ["Options"] = options })).Trim();

    [Fact]
    public async Task Tile_RendersTheKpiCardMarkup()
    {
        var html = await Run(new KpiTileOptions { Label = "Open", Icon = "bi-tools", IconClass = "bg-icon-green", Value = "12" });
        Assert.Equal("<div class=\"kpi-card\"><div class=\"kpi-icon bg-icon-green\"><i aria-hidden=\"true\" class=\"bi bi-tools\"></i></div>"
                     + "<div><div class=\"kpi-value\">12</div><div class=\"kpi-label\">Open</div></div></div>", html);
    }

    [Fact]
    public async Task Tile_WithHref_IsALinkWithItsHint()
    {
        var html = await Run(new KpiTileOptions { Label = "Open", Icon = "bi-tools", Href = "/WorkOrder?status=open", Hint = "Not yet closed", Value = "3" });
        Assert.StartsWith("<a class=\"kpi-card kpi-link text-decoration-none\" href=\"/WorkOrder?status=open\" title=\"Not yet closed\">", html);
        Assert.EndsWith("</a>", html);
    }

    [Fact]
    public async Task Tile_EmptyValueShowsADash_NoIconNoSquare_AndASubLine()
    {
        var html = await Run(new KpiTileOptions { Label = "Held runs", Sub = "since Monday" });
        Assert.Contains("<div class=\"kpi-value\">-</div>", html);
        Assert.DoesNotContain("kpi-icon", html);
        Assert.Contains("<div class=\"kpi-sub\">since Monday</div>", html);
    }

    [Fact]
    public async Task Tile_EncodesItsLabelAndItsValue()
    {
        var html = await Run(new KpiTileOptions { Label = "R&D <x>", Value = "<b>" });
        Assert.Contains("<div class=\"kpi-label\">R&amp;D &lt;x&gt;</div>", html);
        Assert.Contains("<div class=\"kpi-value\">&lt;b&gt;</div>", html);
    }

    // ---- K3: small tiles on detail pages
    [Fact]
    public async Task Compact_AddsItsClass_AndToneColoursTheValue()
    {
        var html = await Run(new KpiTileOptions { Label = "Difference", Compact = true, Tone = "danger", Value = "1.500" });
        Assert.StartsWith("<div class=\"kpi-card kpi-card--compact kpi-card--danger\"><div><div class=\"kpi-value kpi-value--danger\">1.500</div>", html);
        Assert.Contains("<div class=\"kpi-value\">0</div>", await Run(new KpiTileOptions { Label = "Difference", Tone = "", Value = "0" }));
        var css = File.ReadAllText(Path.Combine(RepoRoot(), "PEMS.Web", "wwwroot", "css", "admin.css"));
        Assert.Contains(".kpi-card--compact .kpi-value { font-size: 18px; }", css);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
