using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Manifest;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-841: the organization chart component writes the shell the old Team/OrganizationChart view wrote (summary, vacancy filter, legend, discipline search, chart states, toolbar); the addresses and the texts are options.</summary>
public sealed class OrgChartTests
{
    private static string Render(string culture = "en", string? json = null)
    {
        var options = JsonSerializer.Deserialize<OrgChartOptions>(json ?? ComponentSamples.Get("pems-org-chart")!.ToJsonString(), PemsJson.Options);
        return UiTestRenderer.Instance.RenderAsync("pems-org-chart", new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo(culture)).GetAwaiter().GetResult();
    }

    [Fact]
    public void The_root_carries_the_addresses_and_the_texts_the_script_needs()
    {
        var html = System.Net.WebUtility.HtmlDecode(Render());
        Assert.Contains("id=\"pemsOrgChartRoot\"", html);
        Assert.Contains("data-tree-url=\"/x/team-organization-tree\"", html);
        Assert.Contains("data-disciplines-url=\"/x/team-chart-disciplines\"", html);
        Assert.Contains("data-details-url-template=\"/p/team-details\"", html);
        foreach (var name in new[] { "empty", "error", "vacant", "positions", "members", "view-details", "filter-empty", "no-discipline", "all-disciplines" })
            Assert.Contains($"data-{name}-text=\"", html);
    }

    [Fact]
    public void The_summary_the_vacancy_filter_and_the_legend_are_there()
    {
        var html = Render();
        Assert.Matches(new Regex(@"<div[^>]*id=""orgChartSummary""[^>]*hidden"), html);   // hidden until a tree is loaded
        foreach (var id in new[] { "orgChartStatTotal", "orgChartStatFilled", "orgChartStatVacant", "orgChartStatOccupancy", "orgChartFilterFilled", "orgChartFilterVacant", "orgChartProgressFilled", "orgChartProgressVacant" })
            Assert.Contains($"id=\"{id}\"", html);
        Assert.Equal(3, Regex.Matches(html, "data-filter=\"(all|filled|vacant)\"").Count);
        Assert.Contains("data-filter=\"all\" aria-pressed=\"true\"", html);
        Assert.Equal(5, Regex.Matches(html, "class=\"pems-org-swatch\"").Count);
    }

    [Fact]
    public void The_discipline_search_the_chart_states_and_the_toolbar_are_there()
    {
        var html = Render();
        foreach (var id in new[] { "orgChartDisciplineSearch", "orgChartDisciplineFilter", "orgChartSearch", "orgChartLayout", "orgChartCompact", "orgChartLoading", "orgChartError", "orgChartEmpty", "orgChartViewport", "orgChartCanvas", "orgChartExpandAll", "orgChartCollapseAll", "orgChartZoomIn", "orgChartZoomOut", "orgChartFit", "orgChartFullscreen", "orgChartExportImage", "orgChartExportSvg", "orgChartRetry" })
            Assert.Contains($"id=\"{id}\"", html);
        Assert.Equal(5, Regex.Matches(html, @"<option").Count);   // one discipline placeholder plus four generic d3 layouts
    }

    [Fact]
    public void The_texts_follow_the_language()
    {
        Assert.Contains("بازگشت به تیم‌ها", System.Net.WebUtility.HtmlDecode(Render("fa")));
        Assert.Contains("Back to the teams", Render("en"));
    }

    private const string RowsChart = """{"rows":{"url":"/d/organization-chart-rows","id":"id","parent":"parentId","title":"positionTitle","subtitle":"employeeName","badge":"lifecycle","itemUrl":"/p/position-details?id={id}","kind":{"en":"Position","fa":"سمت"}}}""";

    [Fact]
    public void A_chart_from_rows_names_its_source_and_fields_and_hides_the_team_only_parts()
    {
        // SCRUM-1016 (R3, the baseline Admin position chart): flat rows with a parent field instead of the team tree
        var html = System.Net.WebUtility.HtmlDecode(Render("en", RowsChart));
        Assert.Contains("data-rows-url=\"/d/organization-chart-rows\"", html);
        Assert.DoesNotContain("data-tree-url=", html);
        Assert.Contains("\"parent\":\"parentId\"", html);
        Assert.Contains("\"itemUrl\":\"/p/position-details?id={id}\"", html);
        Assert.Contains("\"kind\":\"Position\"", html);
        Assert.Matches(new Regex(@"id=""orgChartDisciplineFilter""[^>]*hidden|hidden[^>]*id=""orgChartDisciplineFilter"""), html);
        Assert.Matches(new Regex(@"class=""pems-org-legend""[^>]*hidden"), html);
        foreach (var id in new[] { "orgChartExpandAll", "orgChartCollapseAll", "orgChartZoomIn", "orgChartZoomOut", "orgChartFit" })
            Assert.Contains($"id=\"{id}\"", html);
    }

    [Theory]
    [InlineData("https://evil.example/d/rows", "/p/x?id={id}")]
    [InlineData("/x/team-organization-tree", "/p/x?id={id}")]
    public void A_rows_source_is_a_data_source_of_this_site_or_the_chart_keeps_the_team_tree(string url, string itemUrl)
    {
        var json = $$$"""{"treeUrl":"/x/team-organization-tree","rows":{"url":"{{{url}}}","title":"positionTitle","itemUrl":"{{{itemUrl}}}"}}""";
        var html = System.Net.WebUtility.HtmlDecode(Render("en", json));
        Assert.DoesNotContain("data-rows-url=", html);
        Assert.Contains("data-tree-url=\"/x/team-organization-tree\"", html);
    }

    [Fact]
    public void An_item_link_is_only_a_path_of_this_site()
    {
        var html = System.Net.WebUtility.HtmlDecode(Render("en", """{"rows":{"url":"/d/organization-chart-rows","title":"positionTitle","itemUrl":"//evil.example/p"}}"""));
        Assert.Contains("data-rows-url=\"/d/organization-chart-rows\"", html);
        Assert.DoesNotContain("evil.example", html);
    }

    [Fact]
    public void The_script_uses_d3_org_chart_for_both_data_shapes_and_breaks_row_cycles()
    {
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-org-chart.js"));
        Assert.Contains("new d3.OrgChart()", js);
        Assert.Contains("function flattenTeam(tree)", js);
        Assert.Contains("function flattenRows(items)", js);
        Assert.Contains("while (p && index[p] && !seen[p])", js); // a cycle is anchored at the virtual root
        Assert.Contains(".layout(presentation.layout || \"top\")", js);
        Assert.Contains(".connections((presentation.connections || [])", js);
        Assert.Contains(".exportImg({ full: true })", js);   // SCRUM-1036: the image name is chained first
        Assert.Contains(".exportSvg()", js);
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, ".."));
}
