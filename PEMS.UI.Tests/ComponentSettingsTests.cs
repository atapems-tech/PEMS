using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1217 (guideline 10 section 0.4a): a rendered component is name + settings + inputs; every component has the shared settings variant, size and css.</summary>
public sealed class ComponentSettingsTests
{
    private static readonly IServiceProvider Provider = new ServiceCollection().AddPemsUi().BuildServiceProvider();

    [Fact]
    public void Every_manifest_lists_the_shared_settings_and_splits_the_rest_into_settings_and_inputs()
    {
        var catalog = Provider.GetRequiredService<ComponentManifestCatalog>();
        foreach (var key in Provider.GetRequiredService<IPemsComponentRegistry>().Keys)
        {
            var m = catalog.Get(key);
            foreach (var shared in ComponentSettings.Shared) Assert.Contains(shared, m.Settings);
            Assert.Empty(m.Settings.Intersect(m.Inputs));
        }
    }

    [Theory]
    [InlineData("button", "tone", true)]
    [InlineData("button", "size", true)]
    [InlineData("button", "label", false)]
    [InlineData("button", "disabled", false)]
    [InlineData("nav-link", "sub", true)]
    [InlineData("kpi-tile", "sub", false)]
    public void An_option_is_a_setting_or_an_input(string component, string option, bool setting)
        => Assert.Equal(setting, ComponentSettings.IsSetting(component, option));

    [Fact]
    public void The_options_of_a_rendered_component_are_its_settings_then_its_inputs()
    {
        var instance = System.Text.Json.Nodes.JsonNode.Parse("""{"component":"button","settings":{"tone":"danger"},"inputs":{"label":{"en":"Go"}}}""")!.AsObject();
        Assert.Equal("""{"tone":"danger","label":{"en":"Go"}}""", ComponentSettings.Options(instance).ToJsonString());
    }

    [Fact]
    public void The_css_setting_goes_after_the_component_classes_or_becomes_the_class()
    {
        Assert.Equal("""<div class="pems-card mb-3 x" data-pems-size="sm"></div>""", ComponentLook.Stamp("""<div class="pems-card"></div>""", null, "sm", "mb-3  x"));
        Assert.Equal("""<hr class="my-2" />""", ComponentLook.Stamp("""<hr />""", null, null, "my-2"));
        var html = """<div class="a"></div>""";
        Assert.Same(html, ComponentLook.Stamp(html, null, null, "bad\"class"));
    }

    [Fact]
    public void Split_moves_the_old_options_into_settings_and_inputs_in_their_place_and_is_idempotent()
    {
        var page = System.Text.Json.Nodes.JsonNode.Parse("""{"regions":{"main":[{"id":"a","component":"alert","options":{"title":"t","tone":"info"},"visible":"true"},{"id":"d","component":"def:notice","options":{"tone":"x"}}]}}""")!;
        Assert.Equal(2, ComponentSettings.Split(page));
        Assert.Equal("""{"regions":{"main":[{"id":"a","component":"alert","settings":{"tone":"info"},"inputs":{"title":"t"},"visible":"true"},{"id":"d","component":"def:notice","inputs":{"tone":"x"}}]}}""", page.ToJsonString());
        Assert.Equal(0, ComponentSettings.Split(page));
    }
}
