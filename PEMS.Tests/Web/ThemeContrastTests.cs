using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Web;

/// <summary>
/// Persian Turquoise v3 - ممیزی رنگ/چیدمان. دو دسته‌ی تست:
///  ۱) «Cascade واقعی»: توکن‌های مؤثر هر تم با شبیه‌سازی ترتیب بارگذاری فایل‌ها در _Layout و مشخصیت انتخابگر محاسبه می‌شود
///     (نه فقط خواندن بلوک site.css). علت اصلی ظاهر خراب قبلی دقیقاً همین بود: admin.css بعد از site.css یک :root روشن داشت و
///     برای turquoise بلوک اختصاصی نداشت، پس سطح/متن/پس‌زمینه‌ی روشن زیر شیشه‌ی تیره می‌نشست و هیچ تستی آن را نمی‌دید.
///  ۲) کنتراست WCAG جفت‌رنگ‌های واقعی تم (متن، پیوند، وضعیت، دکمه‌ی اصلی، مرز کنترل، فوکوس) روی همین توکن‌های مؤثر.
///  ۳) قراردادهای ساختاری که هر کدام یک باگ چیدمان واقعی را می‌بستند (backdrop-filter روی عنصر دارای Dropdown، position سایدبار
///     موبایل، انتخابگر RTL، data-bs-theme).
/// </summary>
public class ThemeContrastTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
    private static string Web(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root(), "PEMS.Web" }.Concat(parts).ToArray()));
    private static string Css() => StyleSheets.WithColours(StyleSheets.Main);

    // ------------------------------------------------------------------ cascade simulation

    private static readonly Regex Rule = new(@"(?<sel>[^{}]+)\{(?<body>[^{}]*)\}", RegexOptions.Compiled);
    private static readonly Regex Decl = new(@"(?<n>--[\w-]+)\s*:\s*(?<v>[^;]+?)\s*(;|$)", RegexOptions.Compiled);

    /// <summary>
    /// مشخصیت انتخابگرهایی که فقط :root / html / [data-theme] هستند؛ null یعنی این انتخابگر به توکن تم مربوط نیست.
    /// :root=(0,1,0)  [data-theme]=(0,1,0)  html[data-theme]=(0,1,1)  :root[data-theme]=(0,2,0)
    /// </summary>
    private static (int a, int b, int c)? TokenSelectorSpecificity(string selector, string theme)
    {
        selector = selector.Trim();
        var m = Regex.Match(selector, @"^(?<root>:root|html)?(\[data-theme=""(?<t>[\w-]+)""\])?$");
        if (!m.Success || (!m.Groups["root"].Success && !m.Groups["t"].Success)) return null;

        var hasTheme = m.Groups["t"].Success;
        if (hasTheme && m.Groups["t"].Value != theme) return null;   // رول تم دیگر

        var cls = hasTheme ? 1 : 0;                                   // [attr]
        var pseudoClass = m.Groups["root"].Value == ":root" ? 1 : 0;  // :root شبه‌کلاس است
        var element = m.Groups["root"].Value == "html" ? 1 : 0;
        return (0, cls + pseudoClass, element);
    }

    /// <summary>توکن‌های مؤثر یک تم پس از Cascade همه‌ی فایل‌ها (و حل var()).</summary>
    private static Dictionary<string, string> EffectiveTokens(string theme)
    {
        var winners = new Dictionary<string, ((int a, int b, int c) spec, int order, string value)>();
        var order = 0;
        foreach (Match rule in Rule.Matches(Css()))
        {
            order++;
            foreach (var sel in rule.Groups["sel"].Value.Split(','))
            {
                var spec = TokenSelectorSpecificity(sel, theme);
                if (spec == null) continue;
                foreach (Match d in Decl.Matches(rule.Groups["body"].Value))
                {
                    var name = d.Groups["n"].Value;
                    var candidate = (spec.Value, order, d.Groups["v"].Value.Trim());
                    if (!winners.TryGetValue(name, out var cur) || Compare(candidate.Item1, cur.spec) > 0 || (Compare(candidate.Item1, cur.spec) == 0 && order >= cur.order))
                        winners[name] = candidate;
                }
            }
        }

        var raw = winners.ToDictionary(kv => kv.Key, kv => kv.Value.value);
        string Resolve(string v, int depth = 0)
        {
            var m = Regex.Match(v, @"^var\((?<n>--[\w-]+)\)$");
            return m.Success && depth < 8 && raw.TryGetValue(m.Groups["n"].Value, out var next) ? Resolve(next, depth + 1) : v;
        }
        return raw.ToDictionary(kv => kv.Key, kv => Resolve(kv.Value));
    }

    private static int Compare((int a, int b, int c) x, (int a, int b, int c) y)
        => x.a != y.a ? x.a.CompareTo(y.a) : x.b != y.b ? x.b.CompareTo(y.b) : x.c.CompareTo(y.c);

    // ------------------------------------------------------------------ color math

    private static (double r, double g, double b) Rgb(string value)
    {
        value = value.Trim();
        if (value.StartsWith('#'))
        {
            var hex = value[1..];
            if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
            return (int.Parse(hex[..2], NumberStyles.HexNumber), int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber), int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber));
        }
        var m = Regex.Match(value, @"rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)");
        Assert.True(m.Success, "Unsupported colour value: " + value);
        return (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
    }

    private static double Luminance((double r, double g, double b) c)
    {
        double F(double v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * F(c.r) + 0.7152 * F(c.g) + 0.0722 * F(c.b);
    }

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(Rgb(a)), Luminance(Rgb(b)));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static string T(Dictionary<string, string> tokens, string name)
    {
        Assert.True(tokens.TryGetValue(name, out var v), $"token {name} is not defined");
        return v!;
    }

    // ------------------------------------------------------------------ 1) the cascade bug

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    [InlineData("turquoise", true)]
    public void EachTheme_KeepsItsOwnBaseTokens_AfterEveryStylesheetHasLoaded(string theme, bool isDark)
    {
        var tokens = EffectiveTokens(theme);

        var bg = Luminance(Rgb(T(tokens, "--pems-bg")));
        var surface = Luminance(Rgb(T(tokens, "--pems-surface")));
        var text = Luminance(Rgb(T(tokens, "--pems-text")));
        var topbar = Luminance(Rgb(T(tokens, "--pems-topbar-bg")));

        if (isDark)
        {
            // قبلاً turquoise اینجا شکست می‌خورد: bg=#f3f5f8 / surface=#fff / text=#1b2733 از :root ی admin.css
            Assert.True(bg < 0.02, $"{theme}: --pems-bg must be dark, got {T(tokens, "--pems-bg")}");
            Assert.True(surface < 0.03, $"{theme}: --pems-surface must be dark, got {T(tokens, "--pems-surface")}");
            Assert.True(topbar < 0.03, $"{theme}: --pems-topbar-bg must be dark, got {T(tokens, "--pems-topbar-bg")}");
            Assert.True(text > 0.6, $"{theme}: --pems-text must be light, got {T(tokens, "--pems-text")}");
        }
        else
        {
            Assert.True(bg > 0.85 && surface > 0.85, $"{theme}: light base expected");
            Assert.True(text < 0.1, $"{theme}: dark text expected");
        }
    }

    [Fact]
    public void TheBaseColoursOfAThemeAreDeclaredOnce_InTheTokenSheet()
        => Assert.All(StyleSheets.Rules(Css()).Where(r => r.Body.Contains("--pems-bg:")).GroupBy(r => r.Selector), g => Assert.Single(g));

    // ------------------------------------------------------------------ 2) WCAG pairs

    private static readonly string[] Surfaces = { "--pems-bg", "--pems-elev-1", "--pems-elev-2", "--pems-elev-3", "--pems-table-header-bg", "--pems-input-bg" };

    [Fact]
    public void Turquoise_BodyAndMutedText_AreAA_OnEverySurface()
    {
        var t = EffectiveTokens("turquoise");
        foreach (var surface in Surfaces)
            foreach (var fg in new[] { "--pems-text", "--pems-text-muted", "--pems-text-faint" })
                Assert.True(Contrast(T(t, fg), T(t, surface)) >= 4.5, $"{fg} on {surface}: {Contrast(T(t, fg), T(t, surface)):0.00}:1");
    }

    [Fact]
    public void Turquoise_BrandLinkAndAccentText_AreAA_OnEverySurface()
    {
        var t = EffectiveTokens("turquoise");
        foreach (var surface in Surfaces)
            foreach (var fg in new[] { "--pems-turquoise", "--pems-turquoise-bright", "--pems-lapis-light", "--pems-gold", "--pems-accent-dark",
                         "--pems-chart-positive-text", "--pems-chart-warning-text", "--pems-chart-danger-text", "--pems-chart-info-text", "--pems-chart-caution-text" })
                Assert.True(Contrast(T(t, fg), T(t, surface)) >= 4.5, $"{fg} {T(t, fg)} on {surface}: {Contrast(T(t, fg), T(t, surface)):0.00}:1");
    }

    [Fact]
    public void Turquoise_PrimaryButton_DarkTextOnGold_IsAA_AtEveryPointOfTheGradient()
    {
        var t = EffectiveTokens("turquoise");
        foreach (var fill in new[] { "--pems-gold-hi", "--pems-gold", "--pems-gold-lo" })
            Assert.True(Contrast(T(t, "--pems-on-gold"), T(t, fill)) >= 4.5, $"on-gold on {fill}: {Contrast(T(t, "--pems-on-gold"), T(t, fill)):0.00}:1");
        // hover end of the gradient (#ffe08b) is lighter still
        Assert.True(Contrast(T(t, "--pems-on-gold"), "#ffe08b") >= 4.5);
    }

    [Theory]
    [InlineData("--pems-turquoise-dark")]
    [InlineData("--pems-turquoise-deep")]
    [InlineData("--pems-lapis")]
    public void Turquoise_WhiteTextOnSolidBrandFills_IsAA(string fill)
    {
        var t = EffectiveTokens("turquoise");
        Assert.True(Contrast("#ffffff", T(t, fill)) >= 4.5, $"white on {fill}: {Contrast("#ffffff", T(t, fill)):0.00}:1");
    }

    [Fact]
    public void Turquoise_FormControlBorders_AndFocusRing_MeetNonTextContrast()
    {
        var t = EffectiveTokens("turquoise");
        foreach (var surface in new[] { "--pems-elev-1", "--pems-elev-2", "--pems-input-bg" })
        {
            Assert.True(Contrast(T(t, "--pems-border-strong"), T(t, surface)) >= 3.0, $"control border vs {surface}");
            Assert.True(Contrast(T(t, "--pems-focus"), T(t, surface)) >= 3.0, $"focus ring vs {surface}");
        }
        // the input well is darker than the card it sits on, so the field reads as a field
        Assert.True(Luminance(Rgb(T(t, "--pems-input-bg"))) < Luminance(Rgb(T(t, "--pems-elev-1"))));
    }

    [Fact]
    public void Turquoise_ElevationScale_IsStrictlyIncreasing_SoLayersAreDistinguishable()
    {
        var t = EffectiveTokens("turquoise");
        var l = new[] { "--pems-elev-0", "--pems-elev-1", "--pems-elev-2", "--pems-elev-3" }.Select(n => Luminance(Rgb(T(t, n)))).ToArray();

        for (var i = 1; i < l.Length; i++) Assert.True(l[i] > l[i - 1], "elevation " + i + " must be lighter than " + (i - 1));
        // فاصله‌ی روشنایی لایه‌ی شناور از صفحه ≥1.3:1 (اندازه‌گیری‌شده 1.36)؛ جدایی نهایی را حاشیه‌ی فیروزه‌ای ۱px و سایه می‌دهند
        Assert.True(Contrast(T(t, "--pems-elev-3"), T(t, "--pems-elev-0")) >= 1.3, "overlays must be visibly above the page");
    }

    [Fact]
    public void Every_tone_of_a_badge_is_AA_in_every_theme()
    {
        // the shares of the formula as pems-ui.css says them: the fill over the surface, the text over the text colour
        var rule = Rules().Single(r => r.Selector.Contains("[class*=\"pems-badge--\"]", StringComparison.Ordinal)).Body;
        double Share(string of) => double.Parse(Regex.Match(rule, of + @": color-mix\(in srgb, var\(--badge-tone\) (\d+)%").Groups[1].Value, CultureInfo.InvariantCulture) / 100;
        foreach (var theme in new[] { "light", "dark", "turquoise" })
            foreach (var tone in new[] { "success", "danger", "warning", "info", "primary", "accent", "neutral" })
            {
                var tokens = EffectiveTokens(theme);
                string Mixed(double share, string over) => Mix(T(tokens, $"--pems-tone-{tone}"), T(tokens, over), share);
                var ratio = Contrast(Mixed(Share("[^-]color"), "--pems-text"), Mixed(Share("background"), "--pems-surface"));
                Assert.True(ratio >= 4.5, $"{theme}, badge {tone}: {ratio:0.00}:1");
            }

        static string Mix(string colour, string over, double share)
        {
            var (x, y) = (Rgb(colour), Rgb(over));
            int Of(double a, double b) => (int)Math.Round(a * share + b * (1 - share));
            return $"#{Of(x.r, y.r):x2}{Of(x.g, y.g):x2}{Of(x.b, y.b):x2}";
        }
    }
    }

    // ------------------------------------------------------------------ 3) structural layout contracts

    private static List<(string Selector, string Body)> Rules() => StyleSheets.Rules(Css()).ToList();

    [Fact]
    public void Turquoise_NeverAppliesBackdropFilter_ToAnElementThatCanContainADropdown()
    {
        // backdrop-filter یک Containing Block برای فرزندان fixed می‌سازد؛ pems-ui.js همه‌ی Dropdown ها را strategy=fixed باز می‌کند
        var offenders = Rules()
            .Where(r => r.Selector.Contains("[data-theme=\"turquoise\"]") && Regex.IsMatch(r.Selector, @"\.(content-card|kpi-card|vs-panel|pems-topbar|pems-sidebar)$"))
            .Where(r => r.Body.Contains("backdrop-filter"))
            .Select(r => r.Selector).ToList();

        Assert.True(offenders.Count == 0, "backdrop-filter on: " + string.Join("; ", offenders));
    }

    [Fact]
    public void Turquoise_TopbarBlur_LivesOnAPseudoElement_NotOnTheTopbarItself()
    {
        var blur = Rules().Where(r => r.Selector == "[data-theme=\"turquoise\"] .pems-topbar::before" && r.Body.Contains("backdrop-filter")).ToList();

        Assert.NotEmpty(blur);
    }

    [Fact]
    public void Turquoise_SidebarKeepsItsFixedPositionFromTheResponsiveRules()
    {
        // [data-theme] .pems-sidebar { position: relative } (مشخصیت بالاتر) قاعده‌ی fixed موبایل را خنثی می‌کرد
        var offenders = Rules()
            .Where(r => Regex.IsMatch(r.Selector, @"\[data-theme=""turquoise""\]\s+\.pems-sidebar$") && Regex.IsMatch(r.Body, @"(^|;|\s)position\s*:"))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoStylesheet_UsesADescendantThemeSelectorAfterAnHtmlRtlSelector()
    {
        // data-theme روی خودِ <html> است؛ «html[dir="rtl"] [data-theme=...]» هرگز منطبق نمی‌شود (باگ لبه‌ی منوی فعال در فارسی)
        var offenders = StyleSheets.Rules(StyleSheets.Main + StyleSheets.SignIn).Where(r => Regex.IsMatch(r.Selector, @"\[dir=""rtl""\]\s+\[data-theme"));

        Assert.Empty(offenders);
    }

    [Fact]
    public void Turquoise_ActiveSidebarItem_PutsTheMarkerOnTheStartEdge_InBothDirections()
    {
        var rules = Rules();
        var active = string.Join(' ', rules.Where(r => r.Selector.EndsWith("[data-theme=\"turquoise\"] .pems-sidebar .nav-link.active", StringComparison.Ordinal)).Select(r => r.Body));

        // the marker is the logical start edge (left in LTR, right in RTL) with no physical left/right swap.
        Assert.Contains("border-inline-start-color: var(--pems-turquoise)", active);
        Assert.DoesNotMatch(@"border-(left|right)", active);
        Assert.DoesNotContain("background: var(--pems-turquoise)", active);   // a thin edge, never a solid block
    }

    [Fact]
    public void EveryPrimaryButtonFamily_GetsTheSameGoldLookWithDarkText_InTurquoise()
    {
        var rules = Rules();
        foreach (var selector in new[]
        {
            "[data-theme=\"turquoise\"] .btn-pems-solid", "[data-theme=\"turquoise\"] .btn-pems",
            "[data-theme=\"turquoise\"] .admin-page-shell .btn-pems-solid"
        })
        {
            var rule = rules.FirstOrDefault(r => r.Selector == selector && r.Body.Contains("linear-gradient"));
            Assert.True(rule.Selector != null, selector + " has no gold rule");
            Assert.Contains("var(--pems-on-gold)", rule.Body);
            Assert.DoesNotContain("color: #fff", rule.Body);
        }
        var auth = StyleSheets.Rule(StyleSheets.SignIn, "[data-theme=\"turquoise\"] .btn-pems");
        Assert.Contains("var(--pems-on-gold)", auth);
    }

    [Fact]
    public void Layouts_EnableBootstrapDarkColorMode_ForTheTwoDarkBasedThemes_AndNeverForLight()
    {
        // data-bs-theme="dark" فقط برای تم‌های تیره (turquoise و dark)؛ Light بدون ویژگی می‌ماند (null = حذف ویژگی در Razor)
        const string attr = "data-bs-theme=\"@(currentTheme is \"turquoise\" or \"dark\" ? \"dark\" : null)\"";
        Assert.Contains(attr, Web("Views", "Shared", "_Layout.cshtml"));
        Assert.Contains(attr, Web("Views", "Shared", "_AuthLayout.cshtml"));
    }

    [Fact]
    public void Turquoise_MapsBootstrapVariables_ToThePemsTokens_SoNoComponentFallsBackToDefaultBlue()
    {
        var t = EffectiveTokens("turquoise");

        Assert.Equal(T(t, "--pems-text"), T(t, "--bs-body-color"));
        Assert.Equal(T(t, "--pems-bg"), T(t, "--bs-body-bg"));
        Assert.Equal(T(t, "--pems-text-muted"), T(t, "--bs-secondary-color"));
        Assert.Equal(T(t, "--pems-turquoise-bright"), T(t, "--bs-link-color"));
        Assert.Equal(T(t, "--pems-turquoise"), T(t, "--bs-primary"));
        Assert.Equal("95, 224, 210", T(t, "--bs-link-color-rgb"));
        // ... and the mapped link colour itself is readable
        foreach (var surface in Surfaces) Assert.True(Contrast(T(t, "--bs-link-color"), T(t, surface)) >= 4.5, "link on " + surface);
    }

    [Fact]
    public void Turquoise_Palette_IsThreeTileColours_NoLeftoverCopperAsTheActionColour()
    {
        var t = EffectiveTokens("turquoise");

        // the primary action colour is gold, not the old muddy copper
        Assert.Equal(T(t, "--pems-gold"), T(t, "--pems-accent"));
        Assert.NotEqual("#b5651d", T(t, "--pems-accent").ToLowerInvariant());
        // the three tile colours exist and are distinct hues (turquoise is greener/cyan than lapis, gold is warm)
        var (tr, tg, tb) = Rgb(T(t, "--pems-turquoise"));
        var (lr, lg, lb) = Rgb(T(t, "--pems-lapis"));
        var (gr, gg, gb) = Rgb(T(t, "--pems-gold"));
        Assert.True(tg > tr && tb > tr, "turquoise is green/blue dominant");
        Assert.True(lb > lr && lb > lg, "lapis is blue dominant");
        Assert.True(gr > gb && gg > gb, "gold is warm (red/green over blue)");
    }

    // ------------------------------------------------------------------ Light + Dark (ممیزی رنگ)

    private static readonly string[] LightSurfaces = { "--pems-bg", "--pems-surface", "--pems-table-header-bg", "--pems-input-bg" };
    private static readonly string[] DarkSurfaces = { "--pems-bg", "--pems-surface", "--pems-table-header-bg", "--pems-input-bg" };

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void LightAndDark_TextMutedFaintAndLinks_AreAA_OnEverySurface(string theme)
    {
        var t = EffectiveTokens(theme);
        foreach (var surface in theme == "light" ? LightSurfaces : DarkSurfaces)
            foreach (var fg in new[] { "--pems-text", "--pems-text-muted", "--pems-text-faint", "--pems-link", "--pems-steel" })
                Assert.True(Contrast(T(t, fg), T(t, surface)) >= 4.5, $"{theme}: {fg} {T(t, fg)} on {surface} {T(t, surface)}: {Contrast(T(t, fg), T(t, surface)):0.00}:1");
    }

    [Fact]
    public void Dark_BrandPrimary_AndStatusText_AreAA_OnEverySurface()
    {
        var t = EffectiveTokens("dark");
        foreach (var surface in DarkSurfaces)
            foreach (var fg in new[] { "--pems-primary", "--pems-primary-hover", "--pems-chart-positive-text", "--pems-chart-warning-text", "--pems-chart-danger-text", "--pems-chart-info-text", "--pems-chart-caution-text" })
                Assert.True(Contrast(T(t, fg), T(t, surface)) >= 4.5, $"dark: {fg} on {surface}: {Contrast(T(t, fg), T(t, surface)):0.00}:1");
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void LightAndDark_FormControlBorders_AndFocusRing_MeetNonTextContrast(string theme)
    {
        var t = EffectiveTokens(theme);
        foreach (var surface in new[] { "--pems-surface", "--pems-input-bg" })
        {
            Assert.True(Contrast(T(t, "--pems-border-strong"), T(t, surface)) >= 3.0, $"{theme}: control border vs {surface}");
            Assert.True(Contrast(T(t, "--pems-focus"), T(t, surface)) >= 3.0, $"{theme}: focus ring vs {surface}");
        }
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void LightAndDark_PrimaryButton_DarkTextOnAmber_IsAA_AtBothGradientEnds(string theme)
    {
        var t = EffectiveTokens(theme);
        foreach (var fill in new[] { "--pems-cta-start", "--pems-cta-end" })
            Assert.True(Contrast(T(t, "--pems-on-accent"), T(t, fill)) >= 4.5, $"{theme}: on-accent on {fill}: {Contrast(T(t, "--pems-on-accent"), T(t, fill)):0.00}:1");
        Assert.True(Contrast(T(t, "--pems-on-accent"), "#ffcb78") >= 4.5);   // hover start
        Assert.True(Contrast("#ffffff", "#1d4ed8") >= 4.5);                     // active list/pagination/pill fill
    }

    [Fact]
    public void LightAndDark_PrimaryButtonRules_NeverUseWhiteTextOnAmber()
    {
        var css = Css();
        var cta = Regex.Match(css, @":is\(\[data-theme=""light""\], \[data-theme=""dark""\]\) :is\(\.btn-pems-solid[^{]*\{(?<body>[^}]*)\}");
        Assert.True(cta.Success, "primary-action rule not found");
        Assert.Contains("color: var(--pems-on-accent)", cta.Groups["body"].Value);
        Assert.DoesNotContain("color: #fff", cta.Groups["body"].Value);

        var auth = StyleSheets.Rule(StyleSheets.SignIn, ".btn-pems");
        Assert.Contains("color: var(--pems-on-accent)", auth);
        Assert.DoesNotContain("color: #fff", auth);
    }

    [Fact]
    public void ThemeButtonRules_DoNotOutrankTheQuietTableRowActionRule()
    {
        // «.pems-content td .btn-primary» دکمه‌ی ردیف جدول را آرام می‌کند؛ قاعده‌ی تم با «.pems-content .btn-primary»
        // مشخصیت بالاتر می‌گرفت و اقدام‌های ردیف را توپر (طلایی/کهربایی) می‌کرد
        Assert.Contains(".pems-content td .btn-primary", Css());
        Assert.DoesNotContain(Rules(), r => r.Selector.Contains("data-theme") && r.Selector.EndsWith(".pems-content .btn-primary", StringComparison.Ordinal));
    }

    [Fact]
    public void Dark_BootstrapVariables_AreMappedToThePemsTokens()
    {
        var t = EffectiveTokens("dark");

        Assert.Equal(T(t, "--pems-text"), T(t, "--bs-body-color"));
        Assert.Equal(T(t, "--pems-bg"), T(t, "--bs-body-bg"));
        Assert.Equal(T(t, "--pems-text-muted"), T(t, "--bs-secondary-color"));
        Assert.Equal(T(t, "--pems-link"), T(t, "--bs-link-color"));
        foreach (var surface in DarkSurfaces) Assert.True(Contrast(T(t, "--bs-link-color"), T(t, surface)) >= 4.5, "link on " + surface);
    }

    [Fact]
    public void Light_UsesOneBrandBlue_NotBootstrapDefaultBlueForLinksAndPrimary()
    {
        var t = EffectiveTokens("light");

        Assert.Equal(T(t, "--pems-link"), T(t, "--bs-link-color"));
        Assert.NotEqual("#0d6efd", T(t, "--bs-link-color").ToLowerInvariant());
        Assert.NotEqual("13, 110, 253", T(t, "--bs-primary-rgb"));
    }
}
