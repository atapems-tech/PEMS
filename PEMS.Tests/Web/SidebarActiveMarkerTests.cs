using System.Text.RegularExpressions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Web;

/// <summary>The active entry of the side menu has one marker at its start edge (left from left to right, right from right to left), written once.</summary>
public class SidebarActiveMarkerTests
{
    [Fact]
    public void NoSidebarLinkRule_UsesAPhysicalLeftOrRightBorder()
        => Assert.Empty(StyleSheets.Rules(StyleSheets.Main).Where(r => Regex.IsMatch(r.Selector, @"\.pems-sidebar.*\.nav-link") && Regex.IsMatch(r.Body, "border-(left|right)")));

    [Fact]
    public void TheMarker_IsOneStartEdgeRule_WithTheColoursOfTheTheme()
    {
        var css = StyleSheets.Main;
        var link = StyleSheets.Rule(css, ".pems-sidebar .nav-link");
        Assert.Contains("border-inline-start: 3px solid transparent", link);
        Assert.Contains("var(--pems-sidebar-link)", link);
        Assert.Contains("border-inline-start-color: var(--pems-accent)", StyleSheets.Rule(css, ".pems-sidebar .nav-link.active"));
    }
}
