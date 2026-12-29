using System.Globalization;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>B12 (SCRUM-1172): the context button and the context drawer are registered components, so the script finds the same ids and data attributes in both languages.</summary>
public sealed class ContextComponentTests
{
    // the wording of a product area (the module settings of the Help module supply it to the layout); the defaults are neutral
    private static readonly ContextTexts HelpTexts = new(new Dictionary<string, PEMS.UI.Abstractions.TranslatableText>
    {
        ["label"] = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Help"), ("fa", "راهنما")),
        ["hint"] = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Help for this page"), ("fa", "راهنمای این صفحه")),
        ["title"] = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Help"), ("fa", "راهنما")),
        ["noContent"] = PEMS.UI.Abstractions.TranslatableText.Of(("en", "No Help content yet for this page."), ("fa", "هنوز محتوای راهنمایی برای این صفحه ثبت نشده.")),
        ["browse"] = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Browse Help Center"), ("fa", "مرور مرکز راهنما")),
        ["error"] = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Could not load Help content."), ("fa", "بارگذاری محتوای راهنما ممکن نشد.")),
    });

    private static string Render(string key, object options, string culture = "en")
    {
        var html = UiTestRenderer.Instance.RenderAsync(key, new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo(culture)).GetAwaiter().GetResult();
        return System.Net.WebUtility.HtmlDecode(html);
    }

    [Fact]
    public void The_button_opens_the_drawer_with_the_page_help_key()
    {
        var html = Render("context-button", HelpTexts.Apply(new ContextButtonOptions { ContextKey = "work-orders", Icon = "bi-question-circle" }));
        Assert.Contains("<button class=\"btn btn-sm btn-outline-secondary pems-context-btn\" type=\"button\" data-bs-toggle=\"offcanvas\" data-bs-target=\"#pemsContextDrawer\" data-context-key=\"work-orders\" title=\"Help for this page\">", html);
        Assert.Contains("<i class=\"bi bi-question-circle\" aria-hidden=\"true\"></i> Help</button>", html);
    }

    [Fact]
    public void The_defaults_are_neutral_and_name_no_product_area()
    {
        var button = Render("context-button", new ContextButtonOptions { ContextKey = "k" });
        var drawer = Render("context-drawer", new ContextDrawerOptions());
        Assert.DoesNotContain("Help", button + drawer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("bi-info-circle", button);
        Assert.Contains("Details", drawer);
    }

    [Fact]
    public void The_button_is_not_rendered_without_a_help_key()
        => Assert.True(string.IsNullOrWhiteSpace(Render("context-button", new ContextButtonOptions())));

    [Fact]
    public void The_button_speaks_persian_in_persian()
    {
        var html = Render("context-button", HelpTexts.Apply(new ContextButtonOptions { ContextKey = "work-orders", Icon = "bi-question-circle" }), "fa");
        Assert.Contains("title=\"راهنمای این صفحه\"", html);
        Assert.Contains("</i> راهنما</button>", html);
    }

    [Fact]
    public void The_drawer_is_the_offcanvas_the_script_fills()
    {
        var html = Render("context-drawer", HelpTexts.Apply(new ContextDrawerOptions { ContextUrl = "/x/context", ArticleUrl = "/p/article?code={code}", IndexUrl = "/p/index", Icon = "bi-life-preserver" }));
        Assert.Contains("<div id=\"pemsContextDrawer\" class=\"offcanvas offcanvas-end\" tabindex=\"-1\" aria-labelledby=\"pemsContextDrawerLabel\" data-context-url=\"/x/context\" data-article-url=\"/p/article?code={code}\" data-index-url=\"/p/index\"", html);
        Assert.Contains("data-text-no-content=\"No Help content yet for this page.\"", html);
        Assert.Contains("data-text-error=\"Could not load Help content.\"", html);
        Assert.Contains("<div class=\"offcanvas-header border-bottom\">", html);
        Assert.Contains("<h6 class=\"offcanvas-title\" id=\"pemsContextDrawerLabel\"><i class=\"bi bi-life-preserver\" aria-hidden=\"true\"></i> Help</h6>", html);
        Assert.Contains("<button class=\"btn-close\" type=\"button\" data-bs-dismiss=\"offcanvas\" aria-label=\"Close\"></button>", html);
        Assert.Contains("<div class=\"offcanvas-body\" id=\"pemsContextDrawerBody\">", html);
        Assert.DoesNotContain("pems-context-btn", html);   // the trigger lives in the topbar, not in the drawer
    }

    [Fact]
    public void The_drawer_starts_with_the_card_skeleton_and_carries_its_script_templates()
    {
        var html = Render("context-drawer", new ContextDrawerOptions());
        Assert.Contains("class=\"pems-skeleton pems-skeleton--card\"", html);
        Assert.Contains("<span class=\"visually-hidden\">Loading...</span>", html);
        Assert.Contains("data-pems-template=\"context-nocontent\"", html);
        Assert.Contains("data-pems-template=\"context-article\"", html);
    }

    [Fact]
    public void The_drawer_opens_from_the_reading_end_and_speaks_persian_in_persian()
    {
        var html = Render("context-drawer", HelpTexts.Apply(new ContextDrawerOptions()), "fa");
        Assert.Contains("class=\"offcanvas offcanvas-start\"", html);
        Assert.Contains("data-text-browse=\"مرور مرکز راهنما\"", html);
        Assert.Contains("<span class=\"visually-hidden\">در حال بارگذاری...</span>", html);
    }
}
