using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-934, Typed Baseline (owner decision 2026-12-02; SCRUM-1024: variant): every component takes a general variant and a size; without them, or with the base variant default, the output is as before.</summary>
public sealed class ComponentLookTests
{
    private static readonly ComponentManifestCatalog Catalog = new ServiceCollection().AddPemsUi().BuildServiceProvider().GetRequiredService<ComponentManifestCatalog>();

    [Fact]
    public void The_variant_and_size_go_on_the_first_element_of_the_component()
    {
        Assert.Equal("""<div class="pems-card" data-pems-variant="outline" data-pems-size="sm"><span>x</span></div>""",
            ComponentLook.Stamp("""<div class="pems-card"><span>x</span></div>""", "outline", "sm"));
        Assert.Equal("""<!-- c -->  <hr data-pems-variant="minimal" />""", ComponentLook.Stamp("""<!-- c -->  <hr />""", "minimal"));
        Assert.Equal("""<div data-pems-size="lg"></div>""", ComponentLook.Stamp("""<div></div>""", null, "lg"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Eng Docs")]
    [InlineData("x\"><script>")]
    public void Without_a_valid_name_the_output_is_unchanged(string? name)
    {
        const string html = """<div class="pems-card"></div>""";
        Assert.Same(html, ComponentLook.Stamp(html, name, name));
    }

    [Fact]
    public void The_base_variant_default_is_the_baseline_and_writes_nothing()   // SCRUM-1024
    {
        const string html = """<div class="pems-card"></div>""";
        Assert.Same(html, ComponentLook.Stamp(html, ComponentLook.Default));
        Assert.Equal("""<div class="pems-card" data-pems-size="sm"></div>""", ComponentLook.Stamp(html, ComponentLook.Default, "sm"));
        Assert.Null(ComponentLook.Named("default"));
        Assert.Equal("minimal", ComponentLook.Named("minimal"));
        Assert.True(Catalog.Validate("badge", """{"label":"Active","variant":"default"}""").IsValid);
    }

    [Fact]
    public void A_component_that_writes_its_own_variant_keeps_it()
    {
        const string html = """<nav class="pems-stepper" data-pems-variant="icons"></nav>""";
        Assert.Same(html, ComponentLook.Stamp(html, "outline"));
    }

    [Fact]
    public void Every_component_accepts_a_variant_and_a_size_and_a_bad_name_is_refused()
    {
        Assert.True(Catalog.Validate("badge", """{"label":"Active","variant":"outline","size":"sm"}""").IsValid);
        var bad = Catalog.Validate("badge", """{"label":"Active","variant":"Strategy List"}""");
        Assert.False(bad.IsValid);
        Assert.Contains(bad.Errors, e => e.Pointer == "/variant" && e.Code == "pattern");
        Assert.Contains(Catalog.Validate("badge", """{"size":"x y","label":"A"}""").Errors, e => e.Pointer == "/size" && e.Code == "pattern");
        Assert.Contains(Catalog.Validate("badge", """{"variant":"x"}""").Errors, e => e.Code == "required");   // the other checks still run
        Assert.False(Catalog.Validate("badge", """{"label":"Active","mode":"x"}""").IsValid);   // the old screen mode is gone
    }

    [Theory]
    [InlineData("stepper", """{"label":"Stages","steps":[],"variant":"Strategy List"}""")]
    [InlineData("data-grid", """{"id":"g","url":"/d/x","columns":[],"variant":"Strategy List"}""")]
    [InlineData("badge", """{"label":"Active","variant":"Strategy List"}""")]
    [InlineData("badge", """{"label":"Active","variant":7}""")]
    public void A_component_with_its_own_variant_takes_the_same_name_check(string key, string options)   // SCRUM-936
    {
        Assert.Contains(Catalog.Validate(key, options).Errors, e => e.Pointer == "/variant" && e.Code == "pattern");
    }

    [Fact]
    public void An_undeclared_variant_is_not_a_parameter_and_a_declared_one_keeps_its_meaning()
    {
        Assert.DoesNotContain("Variant", Catalog.ToParameters("badge", """{"label":"Active","variant":"outline","size":"sm"}""").Keys);
        Assert.True(ComponentManifestCatalog.Declares(Catalog.Get("data-grid"), ComponentLook.Variant));
        Assert.True(ComponentManifestCatalog.Declares(Catalog.Get("stepper"), ComponentLook.Variant));
        Assert.False(ComponentManifestCatalog.Declares(Catalog.Get("badge"), ComponentLook.Variant));
        Assert.False(ComponentManifestCatalog.Declares(Catalog.Get("badge"), ComponentLook.Size));
    }

    [Fact]
    public void A_legacy_type_is_read_as_the_variant_unless_the_component_gives_type_its_own_meaning()   // SCRUM-1024
    {
        Assert.True(Catalog.Validate("badge", """{"label":"Active","type":"outline"}""").IsValid);
        Assert.Contains(Catalog.Validate("badge", """{"label":"Active","type":"Strategy List"}""").Errors, e => e.Pointer == "/variant" && e.Code == "pattern");
        var grid = Catalog.ToParameters("data-grid", """{"id":"g","url":"/d/x","idField":"id","columns":[],"type":"minimal"}""");
        Assert.Equal("minimal", Assert.IsType<PEMS.UI.Components.DataGridOptions>(grid.Values.Single()).Variant);
        Assert.True(ComponentManifestCatalog.Declares(Catalog.Get("button"), ComponentLook.LegacyVariant));   // the HTML type of a button stays its own
        var options = new System.Text.Json.Nodes.JsonObject { ["type"] = "minimal" };
        Assert.False(ComponentLook.ReadLegacy(options, declaresType: true));
        Assert.True(ComponentLook.ReadLegacy(options, declaresType: false));
        Assert.Equal("minimal", (string?)options["variant"]);
        Assert.False(options.ContainsKey("type"));
    }

    [Fact]
    public async Task A_form_with_a_variant_carries_it_on_its_root_and_one_without_writes_nothing()
    {
        static PEMS.UI.Abstractions.FormDefinition Form(string? variant, string? size) => new()
        {
            Id = "f", Title = "T", Fields = [], SubmitLabel = "Save", Variant = variant, Size = size
        };
        async Task<string> Render(string? variant, string? size) => await UiTestRenderer.Instance.RenderAsync("form", new Dictionary<string, object?>
        {
            ["Definition"] = Form(variant, size), ["State"] = PEMS.UI.Abstractions.FormState.Empty
        }, new System.Globalization.CultureInfo("en"));

        var typed = await Render("compact", "sm");
        Assert.Contains("data-pems-variant=\"compact\"", typed);
        Assert.Contains("data-pems-size=\"sm\"", typed);
        var plain = await Render(null, null);
        Assert.DoesNotContain("data-pems-variant", plain);
        Assert.DoesNotContain("data-pems-size", plain);
        Assert.Equal(plain, await Render("default", null));   // the base variant is the baseline form, byte for byte
    }
}
