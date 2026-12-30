using PEMS.Tests.TestSupport;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace PEMS.Tests.Web;

/// <summary>
/// One shared layer of the UI, one style and script for all pages: it is loaded in the layout, its main agreements (state with an icon, mobile sidebar, one
/// implementation) are there, and its texts are in both languages.
/// </summary>
public class SiteWideUiSystemTests
{
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Web(params string[] parts) => SourceTree.Text(Path.Combine(new[] { Root(), "PEMS.Web" }.Concat(parts).ToArray()));

    [Fact]
    public void TheSheets_KeepKeyContracts()
    {
        Assert.Contains("~/js/pems-ui.js", StyleSheets.Layout);
        var css = StyleSheets.Main;
        Assert.Contains(".pems-sidebar.pems-opened", css);                       // layout script toggles .pems-opened on tablet/phone
        Assert.Contains(".pems-badge--success", css);                                 // every badge family shares one tone map
    }

    [Fact]
    public void Nothing_is_repaired_after_it_is_drawn_and_every_icon_of_the_top_bar_has_its_name()
    {
        Assert.DoesNotContain("MutationObserver", Web("wwwroot", "js", "pems-ui.js"));
        var shell = Web("Views", "Shared", "_Shell.cshtml");
        foreach (var name in new[] { "shell.changeTheme", "shell.notifications" }) Assert.Contains($"aria-label=\"@T(\"{name}\")\"", shell);
        Assert.Contains("<pems-language-switch label=\"@T(\"shell.language\")\"", shell);
    }

    [Fact]
    public void NewKeys_ExistInBothLanguages()
    {
        static Dictionary<string, string> Load(string f) => XDocument.Load(f).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? "", StringComparer.Ordinal);
        var dir = Path.Combine(Root(), "PEMS.Web", "Resources");
        var en = Load(Path.Combine(dir, "SharedResource.resx"));
        var fa = Load(Path.Combine(dir, "SharedResource.fa.resx"));
        foreach (var k in en.Keys.Concat(fa.Keys).Where(k => k.StartsWith("Cm_") || k.StartsWith("Eq_") || k.StartsWith("Ed_") || k.StartsWith("Lt_") || k.StartsWith("Rte_") || k.StartsWith("Wo_") || k.StartsWith("As_")).Distinct())
        {
            Assert.True(en.TryGetValue(k, out var e) && e.Length > 0, $"EN missing {k}");
            Assert.True(fa.TryGetValue(k, out var f) && f.Length > 0, $"FA missing {k}");
        }
    }

    [Fact]
    public void PageTitles_AreLocalizedAtTheSharedHeader_AndEveryLiteralControllerTitleHasAPersianTranslation()
    {
        // B12 (SCRUM-1165): the _PageHeader partial is gone; the layout localizes the page title (the browser tab) at this one shared point
        var header = Web("Views", "Shared", "_Layout.cshtml");
        Assert.Contains("Localizer[s]", header);
        Assert.Contains("ResourceNotFound", header);
        var fa = XDocument.Load(Path.Combine(Root(), "PEMS.Web", "Resources", "SharedResource.fa.resx")).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        var rx = new System.Text.RegularExpressions.Regex(@"ViewData\[""Title""\]\s*=\s*""([^""$]+)""\s*;");
        var missing = new List<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Root(), "PEMS.Web", "Controllers"), "*.cs"))
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(SourceTree.Text(f)))
            {
                var t = m.Groups[1].Value;
                if (!System.Text.RegularExpressions.Regex.IsMatch(t, "[\u0600-\u06FF]") && !fa.Contains(t)) missing.Add(t);
            }
        Assert.True(missing.Count == 0, "Controller page titles without a Persian translation: " + string.Join(", ", missing.Distinct()));
    }
}

