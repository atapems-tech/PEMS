using System.Text.RegularExpressions;
using System.Xml.Linq;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Web;

/// <summary>The dashboard of the managers: the right of each part, the discipline rule, its addresses and texts, the Razor host, the sidebar and the translations.</summary>
public class ExecutiveDashboardControllerTests
{
    private static string RepoRoot()
    {
        var env = Environment.GetEnvironmentVariable("PEMS_REPO_ROOT");
        if (!string.IsNullOrEmpty(env)) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(Path.Combine(dir.FullName, "PEMS.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found; set PEMS_REPO_ROOT");
    }

    private static string Read(params string[] parts) => System.IO.File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

    private static Dictionary<string, string> LoadResx(string file)
        => XDocument.Load(Path.Combine(RepoRoot(), "PEMS.Web", "Resources", file)).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? "");

    // ------------------------------------------------------------------ host page

    [Fact]
    public void TheDashboardPage_ShipsEveryExecString_InBothLanguages_AndTheLinksTheUiNeeds()
    {
        var page = System.Text.Json.Nodes.JsonNode.Parse(PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "executive-dashboard"))!;
        var options = page["payload"]!["regions"]!["content"]!.AsArray().Single()!.Opts();
        var i18n = options["i18n"]!.AsObject();
        Assert.All(i18n.Select(p => p.Key), k => Assert.StartsWith("Exec_", k));
        Assert.Equal("داشبورد مدیریتی", (string)i18n["Exec_Title"]!["fa"]!);
        Assert.Equal("Executive Dashboard", (string)i18n["Exec_Title"]!["en"]!);
        Assert.All(LoadResx("SharedResource.resx").Keys.Where(k => k.StartsWith("Exec_")), k => Assert.True(i18n.ContainsKey(k), k));   // every Exec_ resource is in the definition
        var links = options["links"]!.AsObject();
        foreach (var key in new[] { "Engineering", "EngRejected", "EngInReview", "Vdr", "Procurement", "Cmms", "Correspondence" })
            Assert.True(links.ContainsKey(key), key);
        Assert.Equal("/x/executive-dashboard-data", (string)options["values"]!["dataUrl"]!);
        Assert.Equal("exec-boot", (string)options["bootId"]!);
        Assert.Equal("executive-root", (string)options["id"]!);
        Assert.Equal("/dist/dashboards/dashboards.js", (string)options["module"]!);
    }

    // ------------------------------------------------------------------ navigation + built assets

    [Fact]
    public void Navigation_HasTheDashboardRightAfterHome_InTheMenuDefinition()
    {
        var items = PEMS.Tests.TestSupport.ShippedMenu.All.Where(i => i.ParentKey == null && i.Kind == NavigationMenuItemKinds.Link).OrderBy(i => i.SortOrder).Take(3).ToList();
        Assert.Equal(new[] { "home", "exec.dashboard", "mywork" }, items.Select(i => i.Key));
        Assert.Equal("/p/executive-dashboard", items[1].ExternalPath);   // B12 (SCRUM-1142): the definition is the only sidebar (the former sidebar view is gone)
    }

    [Fact]
    public void TheBuiltBundleExists_SoTheServerNeverNeedsNode()
    {
        foreach (var file in new[] { "dashboards.js", "dashboards.css" })
        {
            var path = Path.Combine(RepoRoot(), "PEMS.Web", "wwwroot", "dist", "dashboards", file);
            Assert.True(System.IO.File.Exists(path), path + " is missing - run `npm run build` in frontend/dashboards");
            Assert.True(new FileInfo(path).Length > 1000);
        }
    }

    [Fact]
    public void TheBuiltCss_IsScopedUnderTheIslandRoot_SoItCannotRestyleThePemsPage()
    {
        var css = Read("PEMS.Web", "wwwroot", "dist", "dashboards", "dashboards.css");
        // no bare utility selectors such as ".p-4{" or ".grid{": each rule starts with the .bk-scope class (or is an at-rule/keyframe)
        var bare = Regex.Matches(css, @"(?:^|\})\s*\.(p-4|mb-3|grid|flex|text-center|rounded|border)\s*\{");
        Assert.Empty(bare);
        Assert.Contains(".bk-scope", css);
        // Tailwind's theme/base/components/utilities layers would lose to Bootstrap's unlayered reboot; only the harmless `properties` fallback layer may remain
        Assert.DoesNotMatch(@"@layer\s+(theme|base|components|utilities)", css);
    }

    // ------------------------------------------------------------------ translations used by the React UI

    private static IEnumerable<string> UiKeys()
    {
        var root = Path.Combine(RepoRoot(), "frontend", "dashboards", "src");
        var used = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.tsx", SearchOption.AllDirectories).Where(f => !f.Contains(Path.Combine("components", "charts"))))
            foreach (Match m in Regex.Matches(System.IO.File.ReadAllText(file), "\\bt\\(\\s*\"(Exec_[A-Za-z_]+)\"")) used.Add(m.Groups[1].Value);
        return used;
    }

    [Fact]
    public void EveryStringTheUiReads_ExistsInBothLanguages()
    {
        var keys = UiKeys().ToList();
        Assert.True(keys.Count > 60, "extraction found only " + keys.Count);
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.fa.resx" })
        {
            var map = LoadResx(file);
            Assert.All(keys, k => Assert.True(map.ContainsKey(k) && map[k].Length > 0, $"{file}: {k}"));
        }
    }

    [Fact]
    public void ComposedKeys_BucketsAttentionItemsAndPlaceholders_AreAllTranslated()
    {
        var en = LoadResx("SharedResource.resx");
        var fa = LoadResx("SharedResource.fa.resx");
        var composed = new List<string>();
        composed.AddRange(new[] { "Approved", "InReview", "Returned", "Draft", "Other" }.Select(b => "Exec_Bucket_" + b));
        composed.AddRange(new[] { "EngRejected", "EngReturned", "EngOverdue", "EngInReview", "VdrOverdue", "VdrResubmission", "LetterResponseOverdue", "ReferralOverdue", "CriticalWorkOrders", "MrDraft" }
            .Select(a => "Exec_Attn_" + a));

        // every attention key the definition can emit has a sentence
        var emitted = ShippedDefinitions.Payload("data-source", "executive-dashboard-data")["parameters"]!["object"]!["attention"]!["list"]!.AsArray()
            .Select(row => "Exec_Attn_" + row!["columns"]!["key"]!.GetValue<string>().Trim('\'')).ToList();
        Assert.Equal(8, emitted.Count);
        composed.AddRange(emitted);

        Assert.All(composed.Distinct(), k => { Assert.True(en.ContainsKey(k), "en " + k); Assert.True(fa.ContainsKey(k), "fa " + k); });

        // placeholders must survive translation ({0}-style tokens are {name} here)
        foreach (var key in en.Keys.Where(k => k.StartsWith("Exec_")))
        {
            var tokens = Regex.Matches(en[key], "\\{[a-z]+\\}").Select(m => m.Value).OrderBy(x => x);
            Assert.Equal(tokens, Regex.Matches(fa[key], "\\{[a-z]+\\}").Select(m => m.Value).OrderBy(x => x));
        }
    }
}
