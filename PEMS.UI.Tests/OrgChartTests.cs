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
        Assert.Contains("data-pems-org-chart", html);
        Assert.Contains("data-tree=\"{", html);
        Assert.Contains("\"url\":\"/x/shop-tree\"", html);
        Assert.Contains("\"parameter\":\"kindId\"", html);
        Assert.Contains("\"itemUrl\":\"/p/team?id={teamId}\"", html);
        Assert.Contains("{size} posts", html);
        foreach (var name in new[] { "empty", "error", "vacant", "root", "view-details", "filter-empty", "limited" })
            Assert.Contains($"data-{name}-text=\"", html);
    }

    [Fact]
    public void The_summary_the_vacancy_filter_and_the_legend_are_there()
    {
        var html = Render();
        Assert.Matches(new Regex(@"<div[^>]*data-org=""summary""[^>]*hidden"), html);   // hidden until a tree is loaded
        foreach (var part in new[] { "totalCount", "filledCount", "vacantCount", "occupancy", "filledChoice", "vacantChoice", "filledBar", "vacantBar" })
            Assert.Contains($"data-org=\"{part}\"", html);
        Assert.Equal(3, Regex.Matches(html, "data-filter=\"(all|filled|vacant)\"").Count);
        Assert.Contains("data-filter=\"all\" aria-pressed=\"true\"", html);
        Assert.Equal(2, Regex.Matches(html, "class=\"pems-org-swatch\"").Count);
        var states = Render(json: """{"tree":{"url":"/x/t","first":"a","levels":{"a":{"id":"id","title":"name","kind":"Plant"}}},"legend":[{"kind":"Post","state":"vacant","label":{"en":"Free","fa":"خالی"}},{"kind":"Plant","label":{"en":"Plant","fa":"کارخانه"}}]}""");
        Assert.Contains("data-state=\"vacant\"", states);
        Assert.Contains("data-tone=\"1\"", states);   // the first line without a state
    }

    [Fact]
    public void The_discipline_search_the_chart_states_and_the_toolbar_are_there()
    {
        var html = Render();
        foreach (var part in new[] { "filterSearch", "filter", "search", "layout", "compact", "loading", "error", "empty", "viewport", "canvas", "expandAll", "collapseAll", "zoomIn", "zoomOut", "fit", "fullscreen", "exportImage", "exportSvg", "retry" })
            Assert.Contains($"data-org=\"{part}\"", html);
        Assert.Equal(5, Regex.Matches(html, @"<option").Count);   // one discipline placeholder plus four generic d3 layouts
    }

    [Fact]
    public void The_texts_follow_the_language()
    {
        Assert.Contains("بازگشت", System.Net.WebUtility.HtmlDecode(Render("fa")));
        Assert.Contains("Search the filter...", Render("en"));
    }

    private const string RowsChart = """{"rows":{"url":"/d/organization-chart-rows","id":"id","parent":"parentId","title":"positionTitle","subtitle":"employeeName","badge":"lifecycle","itemUrl":"/p/position-details?id={id}","kind":{"en":"Position","fa":"سمت"}}}""";

    [Fact]
    public void A_chart_from_rows_names_its_source_and_fields_and_hides_the_team_only_parts()
    {
        // SCRUM-1016 (R3, the baseline Admin position chart): flat rows with a parent field instead of the team tree
        var html = System.Net.WebUtility.HtmlDecode(Render("en", RowsChart));
        Assert.Contains("data-rows-url=\"/d/organization-chart-rows\"", html);
        Assert.DoesNotContain("data-tree=", html);
        Assert.Contains("\"parent\":\"parentId\"", html);
        Assert.Contains("\"itemUrl\":\"/p/position-details?id={id}\"", html);
        Assert.Contains("\"kind\":\"Position\"", html);
        Assert.Matches(new Regex(@"data-org=""filter""[^>]*hidden|hidden[^>]*data-org=""filter"""), html);
        Assert.Matches(new Regex(@"class=""pems-org-legend""[^>]*hidden"), html);
        foreach (var part in new[] { "expandAll", "collapseAll", "zoomIn", "zoomOut", "fit" })
            Assert.Contains($"data-org=\"{part}\"", html);
    }

    [Theory]
    [InlineData("https://evil.example/d/rows", "/p/x?id={id}")]
    [InlineData("/x/shop-tree", "/p/x?id={id}")]
    public void A_rows_source_is_a_data_source_of_this_site_or_the_chart_keeps_the_team_tree(string url, string itemUrl)
    {
        var json = $$$"""{"tree":{"url":"/x/shop-tree","first":"shop","levels":{"shop":{"id":"id","title":"name","kind":"Group"} } },"rows":{"url":"{{{url}}}","title":"positionTitle","itemUrl":"{{{itemUrl}}}" } }""";
        var html = System.Net.WebUtility.HtmlDecode(Render("en", json));
        Assert.DoesNotContain("data-rows-url=", html);
        Assert.Contains("\"url\":\"/x/shop-tree\"", html);
    }

    [Fact]
    public void An_item_link_is_only_a_path_of_this_site()
    {
        var html = System.Net.WebUtility.HtmlDecode(Render("en", """{"rows":{"url":"/d/organization-chart-rows","title":"positionTitle","itemUrl":"//evil.example/p"}}"""));
        Assert.Contains("data-rows-url=\"/d/organization-chart-rows\"", html);
        Assert.DoesNotContain("evil.example", html);
    }

    [Fact]
    public void A_page_may_show_several_charts_and_a_link_is_there_only_when_it_is_named()
    {
        var html = Render("en", RowsChart);
        Assert.DoesNotContain(" id=\"", html);
        Assert.DoesNotContain("href=", html);   // no page of a module is guessed
        Assert.Contains("id=\"positions\"", Render("en", RowsChart.Insert(1, "\"id\":\"positions\",")));
    }

    [Fact]
    public void The_script_draws_with_d3_org_chart_every_chart_of_the_page()
    {
        var js = UiScripts.Read("pems-org-chart");
        foreach (var part in new[] { "new d3.OrgChart()", ".layout('top')", ".exportImg({ full: true })", ".exportSvg()" })
            Assert.Contains(part, js);
        Assert.Contains("Dom.mount('[data-pems-org-chart]', startChart)", js);
        Assert.DoesNotContain("getElementById", js);
    }

    // SCRUM-1299 (E2 IB8a): rows mode gets the team tree's discipline-style filter and staffing summary when the inputs name them
    private const string RowsChartWithFilterAndSummary = """{"rows":{"url":"/d/team-nodes","id":"id","parent":"parent","title":"name","subtitle":"holder","badge":"node-type","filter":"discipline","summary":{"vacant":"holder","active":"is-active","where":{"node-type":"Position"}}}}""";

    [Fact]
    public void Rows_mode_shows_the_filter_and_the_summary_when_named()
    {
        var html = System.Net.WebUtility.HtmlDecode(Render("en", RowsChartWithFilterAndSummary));
        Assert.Contains("data-rows-url=\"/d/team-nodes\"", html);
        Assert.Contains("\"filter\":\"discipline\"", html);
        Assert.Contains("\"summary\":{\"vacant\":\"holder\",\"active\":\"is-active\",\"where\":{\"node-type\":\"Position\"}}", html);
        Assert.DoesNotMatch(new Regex(@"data-org=""filter""[^>]*hidden|hidden[^>]*data-org=""filter"""), html);
        Assert.DoesNotMatch(new Regex(@"data-org=""filterSearch""[^>]*hidden|hidden[^>]*data-org=""filterSearch"""), html);
        Assert.Matches(new Regex(@"<div[^>]*data-org=""summary""[^>]*hidden"), html);   // hidden until the rows are loaded, as for the team tree
        Assert.Equal(3, Regex.Matches(html, "data-filter=\"(all|filled|vacant)\"").Count);
        Assert.Matches(new Regex(@"class=""pems-org-legend""[^>]*hidden"), html);         // the legend stays team-only
        Assert.Contains("\"filter\":\"discipline\"", System.Net.WebUtility.HtmlDecode(Render("fa", RowsChartWithFilterAndSummary)));

        // the script narrows the rows with the shared logic helpers, so the node tests cover what the page does
        var js = UiScripts.Read("pems-org-chart");
        Assert.Contains("Logic.summarizeRows(", js);
        Assert.Contains("Logic.filterRowsByField(", js);
        Assert.Contains("Logic.filterRowsByVacancy(", js);
        Assert.Contains("Logic.rowOptions(", js);
    }

    [Fact]
    public void Without_them_the_output_is_unchanged()
    {
        // parity: a rows chart that names neither keeps the SCRUM-1016 element exactly
        var html = System.Net.WebUtility.HtmlDecode(Render("en", RowsChart));
        Assert.Contains("data-rows=\"{\"id\":\"id\",\"parent\":\"parentId\",\"title\":\"positionTitle\",\"subtitle\":\"employeeName\",\"badge\":\"lifecycle\",\"itemUrl\":\"/p/position-details?id={id}\",\"kind\":\"Position\"}\"", html);
        Assert.DoesNotContain("\"filter\":", html);
        Assert.DoesNotContain("\"summary\":", html);
        Assert.Matches(new Regex(@"data-org=""filter""[^>]*hidden|hidden[^>]*data-org=""filter"""), html);
        Assert.Matches(new Regex(@"data-org=""filterSearch""[^>]*hidden|hidden[^>]*data-org=""filterSearch"""), html);

        // a blank filter or a summary without its vacant field is the same as none
        var blank = System.Net.WebUtility.HtmlDecode(Render("en", """{"rows":{"url":"/d/organization-chart-rows","title":"positionTitle","filter":" ","summary":{"vacant":""}}}"""));
        Assert.DoesNotContain("\"filter\":", blank);
        Assert.DoesNotContain("\"summary\":", blank);
        Assert.Matches(new Regex(@"data-org=""filter""[^>]*hidden|hidden[^>]*data-org=""filter"""), blank);

        // and the team tree keeps its filter shown
        var team = Render();
        Assert.DoesNotMatch(new Regex(@"data-org=""filter""[^>]*hidden|hidden[^>]*data-org=""filter"""), team);
    }
}
