using System.Text.RegularExpressions;

namespace PEMS.UI.Tests;

/// <summary>A page shown in a dialog is written without the header, the menu and what they load; its own scripts, messages and token stay.</summary>
public sealed class FramedPageTests
{
    private static readonly string Layout = UiScripts.Layout().Replace("\r\n", "\n");

    /// <summary>The parts of the layout a framed page does not get: the blocks of <c>@if (!framed)</c> up to the brace that closes them, and the "else" of the other one.</summary>
    private static readonly string Left = string.Concat(Regex.Matches(Layout, @"^( *)(?:@if \(!framed\)|else)\n\1\{\n(.*?)^\1\}\n", RegexOptions.Multiline | RegexOptions.Singleline).Select(m => m.Groups[2].Value));

    [Theory]
    [InlineData("<header class=\"pems-topbar\">")]
    [InlineData("<pems-sidebar items=")]
    [InlineData("SidebarBuilder.BuildAsync(")]
    [InlineData("sidebar-badges.js")]
    [InlineData("pems-sidebar-search.js")]
    [InlineData("pems-command-palette.js")]
    [InlineData("notifications-hub.js")]
    public void The_shell_is_left_out(string part) => Assert.Contains(part, Left);

    [Theory]
    [InlineData("RenderBody()")]
    [InlineData("toast-container")]
    [InlineData("pems-form.js")]
    [InlineData("pems-sidebar.js")]   // it also folds the side navigation inside a page
    [InlineData("shared-layout-1.js")]
    public void What_the_page_needs_stays(string part)
    {
        Assert.Contains(part, Layout);
        Assert.DoesNotContain(part, Left);
    }

    [Fact]
    public void The_browser_says_that_the_page_is_framed_and_a_cache_keeps_both_apart()
    {
        Assert.Contains("Context.Request.Headers[\"Sec-Fetch-Dest\"], \"iframe\"", Layout);
        Assert.Contains("Headers.Append(\"Vary\", \"Sec-Fetch-Dest\")", Layout);
        Assert.Contains("@if (framed)\n        {\n            <div class=\"d-none\">@Html.AntiForgeryToken()</div>", Layout);
    }

    [Fact]
    public void A_framed_page_is_marked_and_the_sheet_leaves_only_its_content()
    {
        Assert.Contains("data-framed=\"@(framed ? \"\" : null)\"", Layout);
        var shell = StyleSheets.Text("pems-shell.css");
        Assert.Contains("[data-framed] :is(.pems-topbar, .pems-sidebar) { display: none !important; }", shell);
        Assert.Contains("[data-framed] .pems-content { margin: 0;", shell);
        Assert.Contains("setAttribute('data-framed', '')", UiScripts.Read("pems-dialog"));   // a browser that did not tell the server
    }

    [Fact]
    public void The_scripts_of_a_component_are_loaded_by_the_mark_the_component_writes()
    {
        var components = string.Concat(Directory.GetFiles(Path.Combine(UiScripts.Root, "PEMS.UI", "Components"), "*.razor")
            .Where(f => !f.EndsWith("PemsScriptTemplates.razor", StringComparison.Ordinal)).Select(File.ReadAllText));
        var marks = Regex.Matches(Layout, @"Has\((""[^)]*"")\)").SelectMany(m => Regex.Matches(m.Groups[1].Value, @"""([\w-]{6,})""")).Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(Layout[Layout.IndexOf("var file in", StringComparison.Ordinal)..Layout.IndexOf("Has(\"data-\" + file", StringComparison.Ordinal)], @"""(pems-[\w-]+)\.js""")
                .Select(m => "data-" + m.Groups[1].Value)).Distinct().ToList();
        Assert.True(marks.Count > 15, "the marks of the layout were not found");
        Assert.All(marks, mark => Assert.Contains(mark, components));
        Assert.Contains("marks.Append(\"data-pems-side-panel\")", Layout);   // it brings parts of other pages, so it needs every script
    }
}
