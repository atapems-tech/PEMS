using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1370: what a page needs that is written as a definition only: texts, a submit button with its own look, values shown once, the choice of a language, notes and a security key.</summary>
public sealed class DefinedPageInputsTests
{
    private static readonly ComponentManifestCatalog Catalog = new(new PemsComponentRegistry());

    private static string Render(string key, string options, string culture = "en")
        => System.Net.WebUtility.HtmlDecode(UiTestRenderer.Instance.RenderAsync(key, Catalog.ToParameters(key, options), new CultureInfo(culture)).GetAwaiter().GetResult());

    [Theory]
    [InlineData("secret-reveal")]
    [InlineData("language-switch")]
    [InlineData("icon-notes")]
    [InlineData("security-key-form")]
    public void The_sample_of_a_new_component_is_valid_and_draws_in_both_languages(string key)
    {
        var sample = Catalog.Get(key).Sample!.ToJsonString();
        Assert.NotEqual(Render(key, sample), Render(key, sample, "fa"));
    }

    [Fact]
    public void A_text_heading_or_link_of_a_definition_writes_its_text_icon_and_value()
    {
        Assert.Equal("<h3 class=\"h5\"><i class=\"bi bi-key me-1 text-success\" aria-hidden=\"true\"></i> Codes: <strong dir=\"auto\"><b></strong></h3>",
            Render("heading", """{"level":3,"css":"h5","icon":"bi-key","iconClass":"text-success","text":{"en":"Codes:"},"value":"<b>"}"""));
        Assert.Contains("کدها", Render("text", """{"text":{"en":"Codes","fa":"کدها"}}""", "fa"));
        Assert.Contains("href=\"/p/home\"", Render("link", """{"text":"Home","href":"/p/home"}"""));
        Assert.DoesNotContain("evil", Render("link", """{"text":"Home","href":"//evil.example"}"""));
        Assert.DoesNotContain("<i", Render("heading", """{"text":"x","icon":"bi-x\" onload=\"y"}"""));
    }

    [Fact]
    public void A_button_draws_its_icon_and_keeps_the_busy_text_hidden()
    {
        var html = Render("button", """{"label":"Send","type":"submit","icon":"bi-send","busy":{"en":"Sending"}}""");
        Assert.Contains("bi bi-send", html);
        Assert.Matches("data-pems-busy(=\"\")? hidden", html);
        Assert.DoesNotContain("pems-btn__face", Render("button", """{"label":"Send"}"""));
    }

    private static string Form(string more, string field, string state = "{}")
        => Render("form", $$"""{"definition":{"id":"f","title":"The title","submitLabel":"Send"{{more}},"fields":[{{field}}]},"state":{{state}}}""");

    [Fact]
    public void A_form_may_hide_its_title_and_give_the_main_button_its_own_look()
    {
        const string field = """{"name":"a","label":"A"}""";
        var own = Form(""","titleHidden":true,"submit":{"css":"btn-danger","icon":"bi-send"}""", field);
        Assert.DoesNotContain("The title", own);
        Assert.Contains("class=\"btn btn-danger\"", own);
        var standard = Form("", field);
        Assert.Contains("The title", standard);
        Assert.Contains("btn-pems-solid", standard);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("textArea")]
    public void A_secret_value_is_never_written_back(string kind)
    {
        const string state = """{"values":{"a":"typed-code"}}""";
        Assert.DoesNotContain("typed-code", Form("", $$"""{"name":"a","label":"A","kind":"{{kind}}","secret":true}""", state));
        Assert.DoesNotContain("typed-code", Form("", """{"name":"a","label":"A","secret":true,"hidden":true}""", state));
        Assert.DoesNotContain("typed-code", Render("form-section", $$"""{"options":{"title":"T","presentation":"summary","fields":[{"name":"a","label":"A","secret":true}]},"state":{{state}}}"""));
        Assert.Contains("typed-code", Form("", $$"""{"name":"a","label":"A","kind":"{{kind}}"}""", state));
    }

    [Fact]
    public void A_check_box_may_have_a_link_of_this_site_at_the_end_of_its_line()
    {
        string Box(string href) => Form("", $$$"""{"name":"a","label":"A","kind":"checkbox","link":{"label":"More","href":"{{{href}}}"}}""");
        Assert.Contains("href=\"/help\"", Box("/help"));
        Assert.DoesNotContain("evil", Box("https://evil.example"));
    }

    [Fact]
    public void Each_value_shown_once_has_its_own_copy_and_print_and_a_long_one_is_a_block()
    {
        var html = Render("secret-reveal", """{"items":[{"label":"Name","value":"one"},{"value":"a\nb"}],"download":"codes.txt"}""");
        Assert.Equal(2, html.Split("data-pems-secret-reveal").Length - 1);
        Assert.Contains("data-secret-value>one</code>", html);
        Assert.Contains("data-secret-value>a\nb</pre>", html);
        Assert.Contains("data-secret-download=\"codes.txt\"", html);
        Assert.DoesNotContain("data-secret-download", Render("secret-reveal", """{"items":[{"value":"one"}]}"""));
    }

    [Fact]
    public void The_language_switch_marks_the_language_of_the_page_and_comes_back_only_inside_this_site()
    {
        const string languages = "\"languages\":[{\"culture\":\"fa\",\"text\":\"FA\"},{\"culture\":\"en\",\"text\":\"EN\"}]";
        var html = Render("language-switch", "{" + languages + ",\"returnUrl\":\"/p/home?a=1\"}", "fa");
        Assert.Matches("active\"[^>]*culture=fa&returnUrl=%2Fp%2Fhome%3Fa%3D1", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-current"));
        Assert.Matches("active\"[^>]*culture=fa[^>]* aria-current=\"true\"", Render("language-switch", "{" + languages + ",\"variant\":\"menu\",\"label\":\"L\"}", "fa"));
        Assert.DoesNotContain("evil", Render("language-switch", "{" + languages + ",\"returnUrl\":\"https://evil.example\"}"));
    }
}
