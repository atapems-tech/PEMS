using System.Globalization;
using System.Text.RegularExpressions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>The parts of a page that stand in the frame of a list: the page engine writes them there, no script moves them.</summary>
public sealed class PagePartsTests
{
    private static readonly GridColumn Name = new() { Key = "name", Header = "Name" };

    private static DataGridOptions List(string? look, GridDockLinks? links = null) => new() { Id = "items", Url = "/d/items", Columns = [Name], Variant = look, DockLinks = links };

    private static DataGridOptions Counts(string? look = null, params GridColumn[] columns)
        => new() { Id = "counts", Url = "/d/counts", PageSize = 1, Columns = columns.Length == 0 ? [Name] : columns, Variant = look };

    private static PageFiltersOptions Filters(string? value = null) => new()
    {
        Id = "filters", ResetUrl = "/p/items",
        Fields = [new PageFilterField { Name = "id", Label = "Id", Hidden = true, Value = "7" }, new PageFilterField { Name = "status", Label = "Status", Kind = "text", Value = value }]
    };

    private static ButtonOptions Create => new() { Label = "New", Href = "/f/item" };
    private static ActionButtonOptions Run => new() { Action = "item-check", Label = "Check" };

    private static ContentBlocksOptions Links(string id, string? look = null, params string[] addresses)
        => new() { Id = id, Variant = look, Blocks = [.. addresses.Select(a => new ContentBlock { Type = "link", Text = "To " + a, Href = a })] };

    private static SidePanelNavOptions Views => new() { Label = "Views", Variant = "segmented", Items = [new NavItem { Label = "Flat", Href = "/p/items?view=flat", Icon = "bi-list" }] };

    /// <summary>A page of these parts, each with its component and the containers around it; white space between elements does not show and is left out.</summary>
    private static async Task<string> PageAsync(params (string Component, object Options, string At)[] parts)
    {
        var page = new PageParts(UiTestRenderer.Instance, CultureInfo.GetCultureInfo("en"));
        var html = "";
        foreach (var (component, options, at) in parts)
            html += $"<section>{await page.WriteAsync(component, new Dictionary<string, object?> { ["Options"] = options }, new PartLook(), at)}</section>";
        var filled = await page.FillAsync(html);
        Assert.DoesNotContain("<!--part:", filled);
        return Regex.Replace(filled, @">\s+<", "><");
    }

    private const string Main = "0section/";

    [Fact]
    public async Task A_list_with_the_minimal_look_takes_the_filters_the_folded_counts_and_the_create_button()
    {
        var html = await PageAsync(("button", Create, Main), ("page-filters", Filters("open"), Main), ("data-grid", Counts("collapsible"), Main), ("data-grid", List("minimal"), Main));
        Assert.StartsWith("<section></section><section></section><section></section><section><div class=\"pems-grid\"", html);
        Assert.Matches("<form[^>]*class=\"[^\"]*pems-page-filters[^\"]*pems-grid__pf-pop\"", html);
        Assert.Matches("<form[^>]*pems-page-filters[^>]* hidden", html);
        Assert.Matches("<form[^>]*data-pems-variant=\"minimal\"", html);   // the bar looks like its list
        Assert.Matches("data-act=\"pageFilters\"[^>]*data-count=\"1\"", html);   // the hidden field is no filter in use
        Assert.Contains("data-act=\"summary\"", html);
        Assert.Matches("<div[^>]*pems-grid--single-row[^>]*pems-grid__summary-dock", html);
        Assert.Matches("<a[^>]*class=\"[^\"]*btn-sm pems-grid__create-btn\"[^>]*href=\"/f/item\"|<a[^>]*href=\"/f/item\"[^>]*class=\"[^\"]*btn-sm pems-grid__create-btn\"", html);
    }

    [Fact]
    public async Task Counts_that_are_not_folded_are_shown_without_a_button_and_a_bar_of_actions_stays_in_the_page()
    {
        var html = await PageAsync(("data-grid", Counts("toolbar", new GridColumn { Key = "_actions", Type = "actions" }), Main), ("data-grid", Counts(), Main), ("data-grid", List("minimal"), Main));
        Assert.StartsWith("<section><div class=\"pems-grid pems-grid--single-row pems-grid--action-bar\"", html);
        Assert.Contains("pems-grid__summary-dock", html);
        Assert.DoesNotContain("data-act=\"summary\"", html);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("cards")]
    public async Task A_plain_list_leaves_the_page_as_it_is(string? look)
    {
        var html = await PageAsync(("button", Create, Main), ("page-filters", Filters(), Main), ("data-grid", Counts(), Main), ("action-button", Run, Main), ("data-grid", List(look), Main));
        Assert.DoesNotContain("<section></section>", html);
        foreach (var none in new[] { "pf-pop", "summary-dock", "create-btn" }) Assert.DoesNotContain(none, html);
    }

    [Fact]
    public async Task An_embedded_list_takes_the_buttons_of_an_action_and_leaves_the_filters()
    {
        var html = await PageAsync(("action-button", Run, Main), ("page-filters", Filters(), Main), ("data-grid", List("embedded"), Main));
        Assert.StartsWith("<section></section><section><div class=\"pems-page-filters-bar\"", html);
        Assert.Matches("<form[^>]*action=\"/a/item-check\"[^>]*class=\"pems-action-button d-inline-flex m-0\"", html);
        Assert.Contains("d-inline-flex align-items-center gap-1 btn-sm pems-grid__create-btn\"", html);
    }

    [Fact]
    public async Task The_filters_and_counts_of_another_part_of_the_page_stay_there()
    {
        var html = await PageAsync(("page-filters", Filters(), "0div/tab:a/"), ("data-grid", Counts(), "0div/tab:a/"), ("data-grid", List("minimal"), "0div/tab:b/"));
        Assert.DoesNotContain("<section></section>", html);
    }

    [Fact]
    public async Task The_named_links_stand_in_the_toolbar_with_their_icons_wherever_the_page_has_them()
    {
        var html = await PageAsync(("content-blocks", Links("actions", null, "/p/one", "/p/two"), Main),
            ("data-grid", List(null, new GridDockLinks { From = "actions, exports", Icons = ["bi-plus-lg", "", "bi-file-earmark-excel"] }), Main),
            ("content-blocks", Links("exports", null, "/a/export"), "1footer/"));
        Assert.StartsWith("<section></section>", html);
        Assert.EndsWith("<section></section>", html);
        Assert.Contains("<a class=\"nav-link btn btn-sm btn-outline-secondary pems-grid__tool-icon\" href=\"/p/one\" title=\"To /p/one\" aria-label=\"To /p/one\"><i class=\"bi bi-plus-lg\"", html);
        Assert.Contains("<a class=\"nav-link btn btn-sm btn-outline-secondary\" href=\"/p/two\">To /p/two</a>", html);
        Assert.Contains("href=\"/a/export\" title=\"To /a/export\" aria-label=\"To /a/export\"><i class=\"bi bi-file-earmark-excel\"", html);
    }

    [Fact]
    public async Task The_navigation_strip_starts_the_toolbar_and_the_view_switch_ends_it()
    {
        var html = await PageAsync(("side-panel-nav", Views, Main), ("content-blocks", Links("nav", "toolbar-strip", "/p/one", "/p/two"), Main), ("data-grid", List("minimal"), Main));
        Assert.Matches("<div class=\"pems-grid__toolbar\"><div class=\"[^\"]*pems-grid__nav-strip\"", html);
        Assert.Matches("<nav class=\"pems-sidenav pems-grid__view-switch\".*</nav><div class=\"pems-grid__tools\">", html);
        Assert.Contains("title=\"Flat\" aria-label=\"Flat\"", html);
    }

    [Fact]
    public async Task The_column_beside_the_list_keeps_its_navigation()
    {
        var html = await PageAsync(("side-panel-nav", Views, "0aside/"), ("data-grid", List("minimal"), "1section/"));
        Assert.DoesNotContain("<section></section>", html);
    }

    [Fact]
    public async Task Two_lists_share_the_parts_in_their_order()
    {
        var html = await PageAsync(("action-button", Run, Main), ("data-grid", List("minimal"), Main), ("action-button", Run, Main), ("data-grid", List("embedded") with { Id = "second" }, Main));
        Assert.Equal(2, Regex.Count(html, "<section></section>"));
        Assert.Equal(2, Regex.Count(html, "action=\"/a/item-check\""));
    }
}
