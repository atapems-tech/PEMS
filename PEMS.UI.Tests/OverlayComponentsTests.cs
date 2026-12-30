using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-338 / #324: overlays and navigation. Texts are inputs; focus, Escape and stacking come from the native dialog, accessibility from the markup.</summary>
public sealed class OverlayComponentsTests : IAsyncLifetime
{
    private ServiceProvider _provider = default!;
    private IPemsComponentRenderer _renderer = default!;

    public Task InitializeAsync()
    {
        _provider = new ServiceCollection().AddPemsUi().BuildServiceProvider();
        _renderer = _provider.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    private static TranslatableText T(string fa, string en) => TranslatableText.Of(("fa", fa), ("en", en));
    private static void Has(string expected, string actual) => Assert.Contains(expected, actual, StringComparison.Ordinal);
    private static void HasNot(string unexpected, string actual) => Assert.DoesNotContain(unexpected, actual, StringComparison.Ordinal);

    private async Task<string> Render(string key, object options, string culture) =>
        WebUtility.HtmlDecode(await _renderer.RenderAsync(key, new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo(culture)));

    // ---- alert
    [Fact]
    public async Task Alert_danger_is_an_alert_and_info_is_a_status()
    {
        var o = new AlertOptions { Title = T("ذخیره نشد", "Could not save"), Message = T("دوباره تلاش کنید", "Try again"), Tone = AlertTone.Danger };
        var en = await Render("alert", o, "en");
        Has("role=\"alert\"", en); Has("alert-danger", en); Has(">Could not save<", en);
        Has(">ذخیره نشد<", await Render("alert", o, "fa"));
        var info = await Render("alert", new AlertOptions { Title = T("ثبت شد", "Saved") }, "en");
        Has("role=\"status\"", info);
    }

    // ---- navigation
    [Fact]
    public async Task Stepper_marks_done_current_and_upcoming_steps()
    {
        var o = new StepperOptions { Label = T("مراحل", "Stages"), Steps = [new Step { Label = T("پیش‌نویس", "Draft"), State = StepState.Done }, new Step { Label = T("بررسی", "Review"), State = StepState.Current }, new Step { Label = T("تأیید", "Approved") }] };
        var html = await Render("stepper", o, "en");
        Has("pems-stepper__step--done", html); Has("pems-stepper__step--current", html); Has("pems-stepper__step--upcoming", html);
        Assert.Equal(1, Regex.Matches(html, "aria-current=\"step\"").Count);
        Assert.Equal(1, Regex.Matches(html, "<span class=\"visually-hidden\">Done</span>").Count);   // told, not only coloured
        Assert.DoesNotContain("tabindex", html);
        Has("<ol class=\"pems-stepper__list\" tabindex=\"0\">", await Render("stepper", o with { Variant = "floating" }, "en"));   // opens with the keyboard too
    }

    [Fact]
    public async Task Menu_is_a_disclosure_of_links()
    {
        var html = await Render("menu", new MenuOptions { Label = T("عملیات", "Actions"), Items = [new MenuItem { Label = T("ویرایش", "Edit"), Href = "/x/edit" }] }, "en");
        Has("<details class=\"pems-menu\" data-pems-menu", html); Has(">Actions</summary>", html); Has("<a class=\"pems-menu__item\" href=\"/x/edit\">Edit</a>", html);
    }

    /// <summary>SCRUM-1469: a link leads to a page of this site; what leads nowhere keeps its words.</summary>
    [Fact]
    public async Task A_trail_and_a_menu_link_to_pages_of_the_site_only()
    {
        var trail = await Render("breadcrumb", new BreadcrumbOptions { Label = "Trail", Items = [new Crumb { Label = "Plan", Href = "/p/plan" },
            new Crumb { Label = "Other", Href = "https://example.test" }, new Crumb { Label = "Here" }] }, "en");
        Has("<a href=\"/p/plan\">Plan</a>", trail); Has("<span>Other</span>", trail); HasNot("example.test", trail);
        var menu = await Render("menu", new MenuOptions { Label = "Actions", Items = [new MenuItem { Label = "Other", Href = "https://example.test" }] }, "en");
        Has("<a class=\"pems-menu__item\">Other</a>", menu);
    }

    [Fact]
    public async Task Side_panel_nav_shows_counts_in_the_locale_digits_and_the_active_folder()
    {
        var o = new SidePanelNavOptions { Label = T("پوشه‌ها", "Folders"), Items = [new NavItem { Label = T("دریافتی", "Inbox"), Href = "/l", Count = 1250, Active = true }, new NavItem { Label = T("ارسالی", "Sent"), Href = "/s" }] };
        var en = await Render("side-panel-nav", o, "en");
        Has("pems-sidenav__item--active", en); Has("aria-current=\"page\"", en); Has(">1,250<", en); Assert.Equal(1, Regex.Matches(en, "aria-current").Count);
        Has("۱٬۲۵۰", await Render("side-panel-nav", o, "fa"));
    }

    // ---- the Bootstrap markup of the pages
    [Fact]
    public async Task An_alert_is_bootstrap_markup()
    {
        var html = await Render("alert", new AlertOptions { Title = T("ثبت شد", "Saved"), Tone = AlertTone.Success }, "en");
        Has("class=\"alert alert-success\" role=\"status\"", html); HasNot("pems-", html);
        Has("class=\"alert alert-danger\" role=\"alert\"", await Render("alert", new AlertOptions { Title = T("خطا", "Error"), Tone = AlertTone.Danger }, "en"));
    }

    [Fact]
    public async Task A_breadcrumb_links_all_but_the_last_item_which_is_the_current_page()
    {
        var o = new BreadcrumbOptions { Label = T("مسیر", "Path"), Items = [new Crumb { Label = T("خانه", "Home"), Href = "/" }, new Crumb { Label = T("اکنون", "Now") }] };
        var html = await Render("breadcrumb", o, "en");
        Has("<ol class=\"breadcrumb mb-0 small\">", html); Has("class=\"breadcrumb-item active\"", html); Has("<a href=\"/\">Home</a>", html); Has("aria-current=\"page\"", html); HasNot("pems-", html);
    }

    [Fact]
    public async Task The_drawer_sits_on_the_requested_side()
    {
        var drawer = await Render("drawer", new DrawerOptions { Id = "d", Title = T("فیلتر", "Filters"), CloseLabel = T("بستن", "Close"), Side = DrawerSide.Start }, "en");
        Has("class=\"offcanvas offcanvas-start\"", drawer); Has("data-bs-dismiss=\"offcanvas\"", drawer); HasNot("<dialog", drawer); Has("aria-labelledby=\"d-title\"", drawer);
    }


    [Fact]
    public void The_overlay_script_and_stylesheet_are_offline_and_idempotent()
    {
        var js = File.ReadAllText(Find("PEMS.UI/wwwroot/pems-dialog.js"));
        Assert.DoesNotContain("http", js); Assert.DoesNotContain("onclick", js); Assert.DoesNotContain("alert(", js);
        Assert.Contains("dataset.pemsInit", js);
        var css = UiScripts.Sheets("pems-ui");
        Assert.DoesNotContain("z-index: 9", css);
    }

    private static string Find(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        return dir is null ? throw new FileNotFoundException(relative) : Path.Combine(dir.FullName, relative);
    }
}
