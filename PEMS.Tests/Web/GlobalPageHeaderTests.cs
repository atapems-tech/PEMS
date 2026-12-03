using PEMS.Tests.TestSupport;
using System.Runtime.CompilerServices;

namespace PEMS.Tests.Web;

/// <summary>
/// قانون سراسری هدر صفحه: هیچ مسیر/URL فنی یا زنجیره‌ی Breadcrumb «Dashboard / Section / Title» به‌عنوان هدر
/// پیش‌فرض رندر نمی‌شود (B12, SCRUM-1165: the former _PageHeader partial is gone; pages use the page-hero component).
/// </summary>
public class GlobalPageHeaderTests
{
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
    private static string Here([CallerFilePath] string p = "") => p;

    [Fact]
    public void Layout_RendersNoPageHeader_AndNoBreadcrumbChain()
    {
        var layout = SourceTree.Text(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", "_Layout.cshtml"));
        Assert.DoesNotContain("_PageHeader", layout);   // the global title row was removed on request: pages use the whole content area
        Assert.DoesNotContain("_Breadcrumb", layout);
        Assert.DoesNotContain("pems-page-title", layout);
        Assert.False(File.Exists(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", "_Breadcrumb.cshtml")));
    }

    [Fact]
    public void ThePageHeaderPartials_AreGone_PagesUseThePageHeroComponent()
    {
        // B12 (SCRUM-1165): the _PageHeader adapter and the PEMS.UI _PemsPageHeader partial had no caller left; a page that wants a title row
        // uses the registered page-hero component
        Assert.False(File.Exists(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", "_PageHeader.cshtml")));
        Assert.False(File.Exists(Path.Combine(Root(), "PEMS.UI", "Views", "Shared", "_PemsPageHeader.cshtml")));
    }

    [Fact]
    public void NoView_RendersItsOwnBreadcrumbChainFromRoute()
    {
        var views = Path.Combine(Root(), "PEMS.Web", "Views");
        foreach (var f in SourceTree.Files(views, "*.cshtml"))
        {
            var t = SourceTree.Text(f);
            Assert.False(t.Contains("pems-breadcrumb") || t.Contains("vs-crumbs"), $"{f} renders its own breadcrumb chain");
        }
    }
}
