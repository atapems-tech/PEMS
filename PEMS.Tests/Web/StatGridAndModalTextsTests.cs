using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-551: the stat tiles (<c>admin-kpi-grid</c>) are a grid on every page, not only inside admin pages.
/// SCRUM-552: the modal titles, badges and labels found in the Sprint 1 review come from resources, not hard-coded English.
/// </summary>
public class StatGridAndModalTextsTests
{
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    [Fact]
    public void TheStatGrid_IsAGridOnEveryPage()
    {
        var css = StyleSheets.Main;
        Assert.Matches(@"(^|\n)\.admin-kpi-grid \{ display: grid; grid-template-columns: repeat\(auto-fit, minmax\(185px, 1fr\)\)", css);   // as many as fit (SCRUM-1249); not scoped to .admin-page
        Assert.Matches(@"@media \(max-width: 992px\)\s*\{[^@]*\.admin-kpi-grid \{ grid-template-columns: repeat\(2, minmax\(0, 1fr\)\); \}", css);
        Assert.Matches(@"@media \(max-width: 576px\)\s*\{[^@]*\.admin-kpi-grid \{ grid-template-columns: 1fr; \}", css);
    }

    [Fact]
    public void TheMixedPersianEnglishTitles_HaveRealPersianValues()
    {
        var fa = Read("PEMS.Web", "Resources", "SharedResource.fa.resx");
        foreach (var key in new[] { "Maintenance Type جدید", "Equipment Class جدید", "Strategy Type جدید", "Evaluation Profile جدید", "Maintenance Strategy Type جدید", "Standard Reference جدید", "Maintenance Activity جدید" })
        {
            var value = Regex.Match(fa, "<data name=\"" + Regex.Escape(key) + "\"[^>]*>\\s*<value>([^<]*)</value>").Groups[1].Value;
            Assert.False(string.IsNullOrEmpty(value), key);
            Assert.DoesNotMatch("[A-Za-z]", value);   // the Persian page shows Persian only
        }
    }
}
