using System.Text.RegularExpressions;

namespace PEMS.UI.Tests;

/// <summary>A page shown in a dialog is written without the header, the menu and what they load; its own scripts, messages and token stay.</summary>
public sealed class FramedPageTests
{
    private static readonly string Layout = UiScripts.Layout();
    private static readonly string Shell = UiScripts.Layout("_Shell");

    [Theory]
    [InlineData("<header class=\"pems-topbar\">")]
    [InlineData("<pems-sidebar items=")]
    [InlineData("SidebarBuilder.BuildAsync(")]
    [InlineData("sidebar-badges.js")]
    [InlineData("pems-sidebar-search.js")]
    [InlineData("pems-command-palette.js")]
    [InlineData("notifications-hub.js")]
    public void The_shell_is_left_out(string part)
    {
        Assert.Contains(part, Shell);
        Assert.DoesNotContain(part, Layout);
    }

    [Fact]
    public void The_document_has_a_place_for_every_part_of_the_shell()
    {
        Assert.Contains("Layout = \"_Layout\";", Shell);
        var parts = Regex.Matches(Shell, @"^@section (\w+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("Menu", parts);
        Assert.All(parts, part => Assert.Contains($"@await RenderSectionAsync(\"{part}\", required: false)", Layout));
    }

    [Theory]
    [InlineData("RenderBody()")]
    [InlineData("toast-container")]
    [InlineData("pems-form.js")]
    [InlineData("pems-sidebar.js")]   // it also folds the side navigation inside a page
    [InlineData("shared-layout-1.js")]
    public void What_the_page_needs_stays(string part) => Assert.Contains(part, Layout);

    [Fact]
    public void The_browser_says_that_the_page_is_framed_and_a_cache_keeps_both_apart()
    {
        var start = File.ReadAllText(Path.Combine(UiScripts.Root, "PEMS.Web", "Views", "_ViewStart.cshtml"));
        Assert.Contains("Context.Request.Headers[\"Sec-Fetch-Dest\"], \"iframe\"", start);
        Assert.Contains("Headers.Append(\"Vary\", \"Sec-Fetch-Dest\")", start);
        Assert.Contains("Layout = framed ? \"_Layout\" : \"_Shell\";", start);
        Assert.Contains("@if (framed)\n        {\n            <div class=\"d-none\">@Html.AntiForgeryToken()</div>", Layout);
    }

    [Fact]
    public void A_framed_page_is_marked_and_the_sheet_leaves_only_its_content()
    {
        Assert.Contains("var framed = !IsSectionDefined(\"Menu\");", Layout);
        Assert.Contains("data-framed=\"@(framed ? \"true\" : null)\"", Layout);
        var shell = UiScripts.Sheets("pems-shell");
        Assert.Contains("[data-framed=\"true\"] :is(.pems-topbar, .pems-sidebar) { display: none !important; }", shell);
        Assert.Contains("[data-framed=\"true\"] .pems-content { margin: 0;", shell);
        Assert.DoesNotContain("[data-framed]", shell);   // Razor writes data-framed="" on every other page: the bare mark says nothing
        Assert.Contains("setAttribute('data-framed', 'true')", UiScripts.Read("pems-dialog"));   // a browser that did not tell the server
    }

    [Fact]
    public void The_scripts_of_a_component_are_loaded_by_the_mark_the_component_writes()
    {
        var components = string.Concat(Directory.GetFiles(Path.Combine(UiScripts.Root, "PEMS.UI", "Components"), "*.razor")
            .Where(f => !f.EndsWith("PemsScriptTemplates.razor", StringComparison.Ordinal)).Select(File.ReadAllText));
        var marks = Regex.Matches(Layout, @"(?:Has\(|, )""((?:data-)?pems-[\w-]+)""\)|\(""([\w-]+)"", ""pems-").Select(m => m.Groups[1].Value + m.Groups[2].Value).Distinct().ToList();
        Assert.True(marks.Count > 15, "the marks of the layout were not found");
        Assert.All(marks, mark => Assert.Contains(mark, components));
        Assert.Contains("marks.Append(\"data-pems-side-panel\")", Layout);   // it brings parts of other pages, so it needs every script
    }
}
