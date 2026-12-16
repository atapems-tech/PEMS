using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using PEMS.Tests.TestSupport;
using PEMS.Web.Models;
using System.Globalization;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.Tests.Ui;

/// <summary>
/// Golden output of shared partials that live in PEMS.UI but are rendered by PEMS.Web (SCRUM-29): moving a partial between projects
/// must not change one byte of what pages receive. Expected HTML is in <c>Ui/Golden/*.html</c>. To record a new golden file set
/// <c>PEMS_GOLDEN_RECORD=1</c> and run the test once on the code that is known to be right, then review the file in the diff.
/// </summary>
public class SharedPartialsGoldenTests
{
    private static async Task<string> RenderAsync(string view, object? model, Action<ViewDataDictionary>? configure = null)
    {
        var host = new PEMS.Tests.TestSupport.ViewRenderHost();
        host.ViewData.Model = model;
        configure?.Invoke(host.ViewData);   // the renderer copies the controller's ViewData
        var result = new ViewResult { ViewData = new ViewDataDictionary(host.ViewData) { Model = model } };
        return await RazorViewRenderer.RenderAsync(host, result, view);
    }

    private static void AssertGolden(string name, string actual)
    {
        var path = Path.Combine(FindGoldenDirectory(), name + ".html");
        if (Environment.GetEnvironmentVariable("PEMS_GOLDEN_RECORD") == "1")
        {
            File.WriteAllText(path, actual);
            return;
        }
        Assert.True(File.Exists(path), $"Golden file missing: {path} (record it with PEMS_GOLDEN_RECORD=1)");
        Assert.Equal(Lf(File.ReadAllText(path)), Lf(actual));   // line-ending style only: Windows checkouts convert the files (autocrlf)
    }

    private static string Lf(string s) => s.Replace("\r\n", "\n");

    private static string FindGoldenDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Tests", "Ui", "Golden"))) dir = dir.Parent;
        return dir is null ? throw new DirectoryNotFoundException("PEMS.Tests/Ui/Golden") : Path.Combine(dir.FullName, "PEMS.Tests", "Ui", "Golden");
    }

    // The _KpiCard partial is retired (SCRUM-337 KpiTile K2); its markup is now <pems-kpi-tile model="..."> (KpiTileComponentTests).

    [Fact]
    public async Task LoadingOverlay_RendersTheSameMarkup() =>
        AssertGolden("loading-overlay", await RenderAsync("~/Views/Shared/_PemsLoadingOverlay.cshtml", null));

    // B12 (SCRUM-1165): the _Pagination and _PageHeader adapters and the PEMS.UI partials behind them had no caller left (lists use the
    // pager component, pages the page hero); they and their golden files are gone.
    private static async Task<string> InCultureAsync(string culture, Func<Task<string>> render)
    {
        var (c, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try { return await render(); }
        finally { CultureInfo.CurrentCulture = c; CultureInfo.CurrentUICulture = ui; }
    }

    // ---- _PemsState (SCRUM-424): the facade page authors call for loading, empty and error states
    private static TranslatableText Tx(string fa, string en) => TranslatableText.Of(("fa", fa), ("en", en));

    public static IEnumerable<object[]> StateCases()
    {
        var action = new StateAction { Label = Tx("افزودن", "Add"), Href = "/x/create" };
        yield return new object[] { "en", new EmptyStateOptions { Title = Tx("رکوردی نیست", "No records"), Description = Tx("اولین رکورد را بسازید", "Create the first record"), Icon = "bi-inbox", Action = action }, "state-empty-en" };
        yield return new object[] { "fa", new EmptyStateOptions { Title = Tx("رکوردی نیست", "No records"), Action = action }, "state-empty-fa" };
        yield return new object[] { "en", new ErrorStateOptions { Title = Tx("بارگذاری نشد", "Could not load"), Description = Tx("دوباره تلاش کنید", "Try again later"), Detail = Tx("کد ۵۰۳", "Code 503"), Action = new StateAction { Label = Tx("تلاش دوباره", "Retry"), Href = "/x" } }, "state-error-en" };
        yield return new object[] { "fa", new ErrorStateOptions { Title = Tx("بارگذاری نشد", "Could not load") }, "state-error-fa" };
        yield return new object[] { "en", new LoadingStateOptions { Title = Tx("در حال بارگذاری", "Loading"), Lines = 3 }, "state-loading-en" };
        yield return new object[] { "fa", new LoadingStateOptions { Title = Tx("در حال بارگذاری", "Loading") }, "state-loading-fa" };
    }

    [Theory]
    [MemberData(nameof(StateCases))]
    public async Task State_facade_renders_the_same_markup(string culture, object options, string golden) =>
        AssertGolden(golden, await InCultureAsync(culture, () => RenderAsync("~/Views/Shared/_PemsState.cshtml", options)));
}
