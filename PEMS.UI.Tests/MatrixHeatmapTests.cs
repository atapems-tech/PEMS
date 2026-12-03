using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1008: the matrix as a heat map (Typed Baseline type "heatmap"): read only, a theme tone per band of the value or of row times column, a link per cell; the default look is unchanged.</summary>
public sealed class MatrixHeatmapTests
{
    private static readonly MatrixAxis[] Scale = [new() { Key = "1", Label = "1" }, new() { Key = "2", Label = "2" }, new() { Key = "3", Label = "3" }];

    private static string Render(MatrixOptions options)
        => UiTestRenderer.Instance.RenderAsync("matrix", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo("en")).GetAwaiter().GetResult();

    private static MatrixOptions Risk(string bandBy) => new()
    {
        Id = "risk",
        Rows = Scale,
        Columns = Scale,
        Cells = new Dictionary<string, MatrixCell> { ["3|3"] = new() { Value = "4" }, ["1|1"] = new() { Value = "2" } },
        ActionUrl = "/a/ignored",
        Variant = "heatmap",
        BandBy = bandBy,
        Bands = [new() { From = 6, Tone = "danger" }, new() { From = 3, To = 5, Tone = "warning" }, new() { To = 2, Tone = "success" }, new() { From = 100, Tone = "red; x" }],
        CellUrl = "/p/risks?f.likelihood={row}&f.impact={column}",
    };

    [Fact]
    public void A_product_heat_map_tones_by_row_times_column_and_links_each_cell()
    {
        var html = System.Net.WebUtility.HtmlDecode(Render(Risk("product")));
        Assert.Contains("pems-matrix--heatmap", html);
        Assert.Contains("data-pems-matrix=\"\"", html);                       // a heat map never posts
        Assert.DoesNotContain("<input", html);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "text-bg-danger").Count);    // 2x3, 3x2, 3x3
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "text-bg-success").Count);   // 1x1, 1x2, 2x1
        Assert.Contains("href=\"/p/risks?f.likelihood=3&f.impact=3\"", html);
        Assert.Contains(">4</a>", html);
    }

    [Fact]
    public void A_value_heat_map_tones_by_the_cell_and_leaves_empty_cells_and_unknown_tones_plain()
    {
        var html = Render(Risk("value") with { CellUrl = null });
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "text-bg-warning"));   // the 4
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "text-bg-success"));   // the 2
        Assert.DoesNotContain("text-bg-red", html);
        Assert.DoesNotContain("<a ", html);
    }

    [Fact]
    public void Without_a_type_the_matrix_is_the_editable_grid_as_before()
    {
        var html = Render(Risk("value") with { Variant = null, CellType = "number" });
        Assert.Contains("data-pems-matrix=\"/a/ignored\"", html);
        Assert.Contains("data-row=\"3\"", html);
        Assert.DoesNotContain("text-bg-", html);
        Assert.DoesNotContain("pems-matrix--heatmap", html);
    }
}
