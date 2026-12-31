using System.Globalization;
using System.Text.Json;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Manifest;

namespace PEMS.UI.Tests;

/// <summary>B12 (SCRUM-1142, audit G10): the product sidebar is the registered sidebar component. It writes the markup of the former sidebar view
/// (accordion sections, subheadings, links, icons, badges) so the look, the icon rail and the keyboard behaviour of pems-sidebar.js stay the same.</summary>
public sealed class SidebarComponentTests
{
    private static string Render()
    {
        var options = JsonSerializer.Deserialize<SidebarOptions>(ComponentSamples.Get("sidebar")!.ToJsonString(), PemsJson.Options)!;
        var html = UiTestRenderer.Instance.RenderAsync("sidebar", new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo("en")).GetAwaiter().GetResult();
        return System.Net.WebUtility.HtmlDecode(html);
    }

    [Fact]
    public void The_sidebar_is_the_nav_the_layout_and_its_scripts_find()
    {
        var html = Render();
        Assert.Contains("<nav class=\"pems-sidebar\" id=\"pemsSidebar\" data-dynamic-sidebar=\"true\"", html);
        Assert.Contains("data-nav-key=\"home\"", html);
        Assert.Matches("class=\"nav-link active\"[^>]* aria-current=\"page\"", html);
        Assert.Contains("aria-label=\"Main menu\"", html);
        Assert.Contains("href=\"/p/home\"", html);
        Assert.Contains("<span class=\"nav-label\">Dashboard</span>", html);
    }

    [Fact]
    public void A_section_is_an_accordion_with_its_chevron_and_a_collapsible_body()
    {
        var html = Render();
        Assert.Contains("class=\"nav-section-title\" data-bs-toggle=\"collapse\" data-bs-target=\"#sec-sec-cmms\" role=\"button\" tabindex=\"0\" aria-expanded=\"false\" data-nav-key=\"sec.cmms\"", html);
        Assert.Contains("nav-section-icon", html);
        Assert.Contains("nav-section-chevron", html);
        Assert.Contains("<div class=\"collapse\" id=\"sec-sec-cmms\">", html);
        Assert.Contains("<div class=\"nav-subheading\" data-nav-key=\"cmms.sub.planning\">Planning</div>", html);
        Assert.Contains("nav-subitem", html);   // the link under a subheading is indented
    }

    [Fact]
    public void A_badge_is_the_hidden_counter_sidebar_badges_fills()
        => Assert.Contains("<span class=\"badge rounded-pill bg-danger ms-auto nav-badge d-none\" data-nav-badge=\"workorders.open\"></span>", Render());

    [Fact]
    public void The_section_id_keeps_letters_and_digits_only()
        => Assert.Equal("sec-sec-proc-wh-2", SidebarOptions.SectionId("sec.proc wh/2"));

    [Fact]
    public void The_script_turns_the_chevron_opens_with_the_keyboard_and_titles_the_icon_rail()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PEMS.UI", "wwwroot", "pems-sidebar.js"))) dir = dir.Parent;
        var js = File.ReadAllText(Path.Combine(dir!.FullName, "PEMS.UI", "wwwroot", "pems-sidebar.js"));
        Assert.Contains("show.bs.collapse", js);
        Assert.Contains("e.key === 'Enter' || e.key === ' '", js);
        Assert.Contains("setAttribute('title'", js);
    }

    [Fact]
    public void The_rail_and_tree_toggles_are_shell_templates_the_script_clones()
    {
        // SCRUM-1280 / SCRUM-1291: pems-sidebar.js builds no markup; the mailbox rail toggle and the side-panel-nav tree toggle are script templates
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PEMS.UI", "wwwroot", "pems-sidebar.js"))) dir = dir.Parent;
        var js = File.ReadAllText(Path.Combine(dir!.FullName, "PEMS.UI", "wwwroot", "pems-sidebar.js"));
        var razor = File.ReadAllText(Path.Combine(dir.FullName, "PEMS.UI", "Components", "PemsScriptTemplates.razor"));
        Assert.DoesNotContain("createElement", js);
        foreach (var name in new[] { "mailbox-rail-toggle", "sidenav-tree-toggle" })
        {
            Assert.Contains("PemsTemplate.clone('" + name + "')", js);
            Assert.Contains($"data-pems-template=\"{name}\"", razor);
        }
        Assert.Contains("<button type=\"button\" class=\"pems-sidenav__tree-toggle\" aria-expanded=\"true\"><i class=\"bi bi-chevron-down\" aria-hidden=\"true\"></i></button>",
            System.Text.RegularExpressions.Regex.Replace(razor, @"\s*\n\s*", " "));
        Assert.Contains("data-pems-fold=", File.ReadAllText(Path.Combine(dir.FullName, "PEMS.UI", "Components", "PemsSidePanelNav.razor")));   // tooltip and aria-label
        Assert.Contains("pems.sidenav.collapsed", js);   // the remembered open/closed state
    }

    [Theory]   // SCRUM-1282: the two labels of the rail toggle are data attributes of its template, the script holds no text of them
    [InlineData("en", "Collapse side panel", "Expand side panel")]
    [InlineData("fa", "جمع کردن منوی کارتابل", "باز کردن منوی کارتابل")]
    public void The_rail_toggle_template_carries_its_labels_in_the_language_of_the_page(string culture, string collapse, string expand)
    {
        var html = System.Net.WebUtility.HtmlDecode(UiTestRenderer.Instance.RenderAsync("script-templates",
            new Dictionary<string, object?> { ["Options"] = new ScriptTemplatesOptions { Set = ScriptTemplateSet.Shell } }, new CultureInfo(culture)).GetAwaiter().GetResult());
        var button = System.Text.RegularExpressions.Regex.Match(html, "<template data-pems-template=\"mailbox-rail-toggle\">(<button[^>]*>)").Groups[1].Value;
        Assert.Contains($"data-label-collapse=\"{collapse}\"", button);
        Assert.Contains($"data-label-expand=\"{expand}\"", button);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PEMS.UI", "wwwroot", "pems-sidebar.js"))) dir = dir.Parent;
        var js = File.ReadAllText(Path.Combine(dir!.FullName, "PEMS.UI", "wwwroot", "pems-sidebar.js"));
        Assert.DoesNotContain(collapse, js);
        Assert.DoesNotContain(expand, js);
        Assert.Contains("btn.getAttribute(collapsed ? 'data-label-expand' : 'data-label-collapse')", js);
    }
}
