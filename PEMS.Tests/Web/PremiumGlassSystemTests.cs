using System.Runtime.CompilerServices;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Web;

/// <summary>
/// The glass look of the themes: dark dominates in Turquoise and turquoise is only an accent, the glass and elevation tokens are there, the focus ring is
/// visible and prefers-reduced-motion is respected. Reads the files, as ThemeSystemTests; no database or host.
/// </summary>
public class PremiumGlassSystemTests
{
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Ui(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root(), "PEMS.UI" }.Concat(parts).ToArray()));   // shared partials moved to PEMS.UI (SCRUM-29)

    [Fact]
    public void TurquoiseTheme_BackgroundIsVeryDark_InkTealBase()
    {
        var css = Ui("wwwroot", "tokens.css");   // the turquoise block moved to tokens.css (SCRUM-476)
        // v3: the selector is :root[data-theme], stronger than the :root of admin.css
        var start = css.IndexOf(":root[data-theme=\"turquoise\"] {", StringComparison.Ordinal);
        Assert.True(start >= 0, "turquoise token block must exist");
        var end = css.IndexOf("\n}", start, StringComparison.Ordinal);
        var block = css.Substring(start, end - start);

        // the base is still dark (v3: ink with turquoise, no neutral grey)
        Assert.Contains("--pems-bg: #061219;", block);
        Assert.Contains("color-scheme: dark;", block);
        Assert.Contains("--pems-elev-0", block);
        Assert.Contains("--pems-elev-1", block);
        Assert.Contains("--pems-elev-2", block);
        Assert.Contains("--pems-glass-bg", block);
        Assert.Contains("--pems-glass-blur", block);
        Assert.Contains("--pems-accent-glow", block);
    }

    [Fact]
    public void Turquoise_ActiveMenuEntry_HasAThinEdge_NotASolidFill()
    {
        var rule = StyleSheets.Rule(StyleSheets.Main, "[data-theme=\"turquoise\"] .pems-sidebar .nav-link.active");
        Assert.DoesNotContain("background: var(--pems-turquoise)", rule);
        Assert.Contains("border-inline-start-color: var(--pems-turquoise)", rule);
    }

    [Fact]
    public void Turquoise_TablesStayOpaque_NotGlass()
    {
        var rule = StyleSheets.Rule(StyleSheets.Main, "[data-theme=\"turquoise\"] .table");
        Assert.Contains("var(--pems-elev-1)", rule);
        Assert.DoesNotContain("backdrop-filter", rule);
    }

    [Fact]
    public void TheSheets_RespectReducedMotion_AndShowTheKeyboardFocus()
    {
        var css = StyleSheets.Main;
        Assert.Contains("prefers-reduced-motion: reduce", css);
        Assert.Contains("animation-duration: .01ms !important;", StyleSheets.Text("pems-ui.css"));
        Assert.Contains("outline-offset: 2px", StyleSheets.Rule(css, "a:focus-visible"));
    }

    [Fact]
    public void AuthCss_TurquoiseLoginCard_UsesGlassTokens()
    {
        Assert.Contains("var(--pems-glass-bg-strong", StyleSheets.Rule(StyleSheets.SignIn, "[data-theme=\"turquoise\"] .auth-card"));
    }
}
