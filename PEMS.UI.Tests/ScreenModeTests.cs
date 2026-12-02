using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-934: every component takes a screen mode (owner decision 2026-12-02); no mode leaves the output as it was.</summary>
public sealed class ScreenModeTests
{
    private static readonly ComponentManifestCatalog Catalog = new ServiceCollection().AddPemsUi().BuildServiceProvider().GetRequiredService<ComponentManifestCatalog>();

    [Fact]
    public void The_mode_goes_on_the_first_element_of_the_component()
    {
        Assert.Equal("""<div class="pems-card" data-mode="eng-docs"><span>x</span></div>""",
            ScreenMode.Stamp("""<div class="pems-card"><span>x</span></div>""", "eng-docs"));
        Assert.Equal("""<!-- c -->  <hr data-mode="compact" />""", ScreenMode.Stamp("""<!-- c -->  <hr />""", "compact"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Eng Docs")]
    [InlineData("x\"><script>")]
    public void Without_a_valid_mode_the_output_is_unchanged(string? mode)
    {
        const string html = """<div class="pems-card"></div>""";
        Assert.Same(html, ScreenMode.Stamp(html, mode));
    }

    [Fact]
    public void A_component_that_writes_its_own_mode_keeps_it()
    {
        const string html = """<nav class="pems-stepper" data-mode="vdr-details"></nav>""";
        Assert.Same(html, ScreenMode.Stamp(html, "vdr-details"));
    }

    [Fact]
    public void Every_component_accepts_a_mode_and_a_bad_name_is_refused()
    {
        Assert.True(Catalog.Validate("badge", """{"label":"Active","mode":"strategy-list"}""").IsValid);
        var bad = Catalog.Validate("badge", """{"label":"Active","mode":"Strategy List"}""");
        Assert.False(bad.IsValid);
        Assert.Contains(bad.Errors, e => e.Pointer == "/mode" && e.Code == "pattern");
        Assert.Contains(Catalog.Validate("badge", """{"mode":"x"}""").Errors, e => e.Code == "required");   // the other checks still run
    }

    [Theory]
    [InlineData("stepper", """{"label":"Stages","steps":[],"mode":"Strategy List"}""")]
    [InlineData("badge", """{"label":"Active","mode":"Strategy List"}""")]
    [InlineData("badge", """{"label":"Active","mode":7}""")]
    public void A_component_with_its_own_mode_takes_the_same_name_check(string key, string options)   // SCRUM-936
    {
        Assert.Contains(Catalog.Validate(key, options).Errors, e => e.Pointer == "/mode" && e.Code == "pattern");
        Assert.True(Catalog.Validate(key, options.Replace("\"Strategy List\"", "\"vdr-details\"").Replace(":7}", ":\"vdr-details\"}")).IsValid);
    }

    [Fact]
    public void The_mode_is_not_a_parameter_of_a_component_that_does_not_declare_it_and_stays_one_where_it_does()
    {
        Assert.DoesNotContain("Mode", Catalog.ToParameters("badge", """{"label":"Active","mode":"strategy-list"}""").Keys);
        Assert.True(ComponentManifestCatalog.DeclaresMode(Catalog.Get("data-grid")));
        Assert.True(ComponentManifestCatalog.DeclaresMode(Catalog.Get("stepper")));
        Assert.False(ComponentManifestCatalog.DeclaresMode(Catalog.Get("badge")));
    }

    [Fact]
    public async Task A_form_with_a_mode_carries_it_on_its_root_and_one_without_writes_nothing()
    {
        static PEMS.UI.Abstractions.FormDefinition Form(string? mode) => new()
        {
            Id = "f", Title = "T", Fields = [], SubmitLabel = "Save", Mode = mode
        };
        async Task<string> Render(string? mode) => await UiTestRenderer.Instance.RenderAsync("form", new Dictionary<string, object?>
        {
            ["Definition"] = Form(mode), ["State"] = PEMS.UI.Abstractions.FormState.Empty
        }, new System.Globalization.CultureInfo("en"));

        Assert.Contains("data-mode=\"strategy-edit\"", await Render("strategy-edit"));
        Assert.DoesNotContain("data-mode", await Render(null));
    }
}
