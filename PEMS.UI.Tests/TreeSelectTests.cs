using System.Globalization;
using System.Runtime.CompilerServices;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>
/// SCRUM-513, SCRUM-1222: a select field with a tree (<see cref="FieldDescriptor.Tree"/>) writes a hidden input, a button, a closed panel with a search box and an empty tree;
/// the script reads the tree one level at a time from the field's source. The standalone pems-tree-select is no longer registered.
/// </summary>
public sealed class TreeSelectTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    private static string Render(FieldDescriptor field, string? value = null, string culture = "en")
        => UiTestRenderer.Instance.RenderAsync<PemsField>(new Dictionary<string, object?> { [nameof(PemsField.Descriptor)] = field, [nameof(PemsField.Value)] = value }, new CultureInfo(culture)).GetAwaiter().GetResult();

    private static FieldDescriptor Location() => new()
    {
        Name = "FunctionalLocationId", Label = TranslatableText.Of(("en", "Location"), ("fa", "مکان")), Kind = FieldKind.Select,
        Tree = new() { Source = "/x/functional-location-tree-nodes" },
        Options = [new() { Value = "2", Label = TranslatableText.Of(("en", "U100-CW - Cooling water"), ("fa", "U100-CW - آب خنک‌کننده")) }]
    };

    [Fact]
    public void The_field_posts_the_id_shows_the_selected_text_and_starts_with_a_closed_panel()
    {
        var html = System.Net.WebUtility.HtmlDecode(Render(Location(), "2"));
        Assert.Contains("data-pems-tree-select", html);
        Assert.Contains("data-url=\"/x/functional-location-tree-nodes\"", html);
        Assert.Matches("<input type=\"hidden\" id=\"[^\"]+\" name=\"FunctionalLocationId\" value=\"2\"", html);
        Assert.Contains(">U100-CW - Cooling water</button>", html);
        Assert.Contains("aria-haspopup=\"tree\"", html);
        Assert.Contains("aria-expanded=\"false\"", html);
        Assert.Matches("_panel\" hidden", html);
        Assert.Contains("role=\"tree\"", html);
        Assert.Contains("aria-label=\"Search\"", html);
        Assert.Matches("<label[^>]*id=\"([^\"]+)-label\"", html);   // the label names the button (a hidden input has no label)
        Assert.Contains("-label ", html);
        Assert.DoesNotContain("<select", html);
    }

    [Fact]
    public void The_texts_are_in_the_language_of_the_request_and_a_definition_text_wins()
    {
        var fa = Render(Location(), culture: "fa");
        Assert.Contains("data-loading=\"در حال بارگذاری…\"", System.Net.WebUtility.HtmlDecode(fa));
        Assert.Contains(">انتخاب کنید</button>", System.Net.WebUtility.HtmlDecode(fa));
        var own = Render(Location() with { Tree = new() { Source = "/x/t", More = TranslatableText.Of(("en", "Next 20"), ("fa", "۲۰ مورد بعد")) } });
        Assert.Contains("data-more=\"Next 20\"", own);
    }

    [Fact]
    public void A_read_only_field_disables_the_button_and_a_select_without_a_tree_is_unchanged()
    {
        var html = Render(Location() with { ReadOnly = true, Required = true });
        Assert.Contains("disabled", html);
        Assert.Contains("aria-required=\"true\"", html);
        Assert.Matches("type=\"hidden\"[^>]* required", html);   // the script asks for it before the form is sent
        Assert.Contains("This field is required.", html);
        var plain = Render(Location() with { Tree = null }, "2");
        Assert.Contains("<select", plain);
        Assert.DoesNotContain("data-pems-tree-select", plain);
        Assert.DoesNotContain("-label\"", plain);
    }

    [Fact]
    public void The_standalone_control_is_gone()
    {
        Assert.DoesNotContain("tree-select", new PEMS.UI.Rendering.PemsComponentRegistry().Keys);
        Assert.DoesNotContain("pems-tree-select\")]", Read("PEMS.UI", "TagHelpers", "PemsGridTagHelpers.cs"));
    }

    [Fact]
    public void The_script_pages_a_level_searches_the_whole_tree_and_follows_the_tree_keyboard_pattern()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-tree-select.js");
        foreach (var key in new[] { "ArrowDown", "ArrowUp", "ArrowLeft", "ArrowRight", "Home", "End", "Enter", "Escape" }) Assert.Contains("'" + key + "'", js);
        Assert.Contains("SEARCH_MIN = 2", js);
        Assert.Contains("data.hasMore", js);
        Assert.Contains("parentId", js);
        Assert.Contains("Dom.tpl", js);              // the markup is the registered script template, not a string or createElement
        Assert.Contains("'ts-item'", js);
        Assert.DoesNotContain("createElement", js);
        Assert.Contains("'aria-expanded'", js);
        Assert.DoesNotContain("innerHTML", js);          // nodes are built as elements, the text goes in as text
        Assert.DoesNotMatch("https?://", js);
        var css = Read("PEMS.UI", "wwwroot", "pems-select.css");
        Assert.Contains(".pems-tree-select__panel", css);
        Assert.DoesNotMatch(@"(margin|padding)-(left|right)\s*:", css);
    }

    [Fact]
    public void The_node_and_more_row_templates_are_registered_in_the_layout_set()
    {
        var razor = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        Assert.Contains("data-pems-template=\"ts-item\"", razor);
        Assert.Contains("data-pems-template=\"ts-more\"", razor);
    }

    [Fact]
    public void The_layout_loads_the_script_after_the_select_script()
    {
        var layout = Read("PEMS.Web", "Views", "Shared", "_Layout.cshtml");
        Assert.True(layout.IndexOf("pems-select.js", StringComparison.Ordinal) < layout.IndexOf("pems-tree-select.js", StringComparison.Ordinal));
    }
}
