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
    [InlineData("@RenderBody()")]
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
}
