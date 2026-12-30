using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-526, SCRUM-527: a merge (97e11c85) dropped lines from the main layout without any test failing.
/// Every data-pems action (the notification bell, Back, print, check-all) lost its script.
/// Every layout that renders pages with these features must load them.
/// </summary>
public class MainLayoutAssetsTests
{
    [Theory]
    [InlineData("_Layout.cshtml", "~/js/pems-actions.js")]
    [InlineData("_Layout.cshtml", "<pems-script-templates set=\"shell\">")]
    [InlineData("_AuthLayout.cshtml", "~/js/pems-actions.js")]
    public void Layout_LoadsWhatItsPagesUse(string layout, string asset) =>
        Assert.Contains(asset, File.ReadAllText(Path.Combine(RepoRoot(), "PEMS.Web", "Views", "Shared", layout)));

    [Fact]
    public void TheNotificationBell_RunsThroughTheActionsScript()
    {
        var layout = StyleSheets.Layout;
        Assert.Contains("data-pems-click=\"call\" data-pems-fn=\"loadNotifDropdown\"", layout);
        // the actions script must come before the page scripts that rely on it
        Assert.True(layout.IndexOf("~/js/pems-actions.js", StringComparison.Ordinal) < layout.IndexOf("@await RenderSectionAsync(\"Scripts\"", StringComparison.Ordinal));
    }

    [Fact]
    public void ScriptTemplates_ComeBeforeTheScriptsThatCloneThemAtStartUp()
    {
        // SCRUM-536: the shell set came after pems-sidebar-search.js, whose auto-start threw "no <template sb-search>" on every page
        var text = StyleSheets.Layout;
        var lastTemplate = text.LastIndexOf("<pems-script-templates", StringComparison.Ordinal);
        Assert.True(lastTemplate > 0);
        Assert.True(lastTemplate < text.IndexOf("<script", text.IndexOf("<main ", StringComparison.Ordinal), StringComparison.Ordinal), "a script comes before the templates");
        foreach (var script in new[] { "~/_content/PEMS.UI/pems-errors.js", "~/js/pems-sidebar-search.js", "~/_content/PEMS.UI/pems-command-palette.js", "~/js/pems-template.js" })
        {
            var at = text.IndexOf(script, StringComparison.Ordinal);
            Assert.True(at > lastTemplate, script + " must come after the script templates");
        }
    }

    [Fact]
    public void An_arrow_points_the_other_way_from_right_to_left_by_one_rule_of_both_frames()
    {
        foreach (var layout in new[] { "_AuthLayout.cshtml", "_Layout.cshtml" })
            Assert.Contains("pems-bootstrap.css", File.ReadAllText(Path.Combine(RepoRoot(), "PEMS.Web", "Views", "Shared", layout)));
        Assert.Matches(@"\[dir=""rtl""\] :is\([^)]*\.bi-arrow-left,[^)]*\)::before \{ transform: scaleX\(-1\); \}", StyleSheets.Text("pems-bootstrap.css"));
        foreach (var file in new[] { "pems-shell.css", "pems-grid-toolbar.css" }) Assert.DoesNotMatch(@"\[dir=""rtl""\][^{]*(\.bi-|> i\b)", StyleSheets.Text(file));   // twice mirrored is not mirrored
    }

    [Fact]
    public void Both_frames_load_the_scripts_and_styles_a_defined_page_needs()
    {
        // SCRUM-1370: a page the engines draw brings no script section of its own
        foreach (var layout in new[] { "_AuthLayout.cshtml", "_Layout.cshtml" })
        {
            var text = File.ReadAllText(Path.Combine(RepoRoot(), "PEMS.Web", "Views", "Shared", layout));
            foreach (var asset in new[] { "pems-ui.css", "pems-views.css", "pems-form.js", "pems-secret-reveal.js" }) Assert.Contains(asset, text);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
