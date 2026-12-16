using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>
/// SCRUM-1251 (redesign W1-B, design §3.4d): the slug field. A text field with <c>slugFrom</c>, <c>slugCheck</c> or <c>slugFrozen</c> is read-only and left to right;
/// a draft follows its source and checks its siblings (pems-slug.js), a published one only shows the fixed-slug hint. The rule is one in C# and in the script:
/// both run <c>tools/js-tests/slug-cases.json</c>. A field without the inputs renders as before.
/// </summary>
public sealed class SlugInputTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static FieldDescriptor Slug => new() { Name = "slug", Label = T("Slug", "نامک") };

    private static string Render(FieldDescriptor d, string culture = "en", string? value = null)
        => WebUtility.HtmlDecode(UiTestRenderer.Instance.RenderAsync("field", new Dictionary<string, object?> { ["Descriptor"] = d, ["Value"] = value }, new CultureInfo(culture)).GetAwaiter().GetResult());

    private static JsonObject SlugConfig(string html)
    {
        // from the raw render: the attribute value is the HTML-encoded JSON
        var m = Regex.Match(html, "data-pems-slug=\"([^\"]*)\"");
        Assert.True(m.Success, "no data-pems-slug attribute");
        return (JsonObject)JsonNode.Parse(WebUtility.HtmlDecode(m.Groups[1].Value))!;
    }

    private static string RawRender(FieldDescriptor d, string culture = "en")
        => UiTestRenderer.Instance.RenderAsync("field", new Dictionary<string, object?> { ["Descriptor"] = d }, new CultureInfo(culture)).GetAwaiter().GetResult();

    private static JsonObject Fixture() => (JsonObject)JsonNode.Parse(Read("tools", "js-tests", "slug-cases.json"))!;

    [Fact]
    public void The_rule_gives_the_answers_of_the_shared_cases()
    {
        var cases = Fixture()["cases"]!.AsArray();
        Assert.NotEmpty(cases);
        foreach (var c in cases)
        {
            var name = (string)c!["name"]!;
            var slug = (string)c!["slug"]!;
            Assert.Equal(slug, SlugRule.Make(name));
            Assert.True(slug.Length == 0 || SlugRule.IsValid(SlugRule.Make(name)), name);
        }
    }

    [Fact]
    public void The_format_check_gives_the_answers_of_the_shared_cases()
    {
        foreach (var v in Fixture()["valid"]!.AsArray()) Assert.True(SlugRule.IsValid((string)v!), (string)v!);
        foreach (var v in Fixture()["invalid"]!.AsArray()) Assert.False(SlugRule.IsValid((string)v!), (string)v!);
        Assert.False(SlugRule.IsValid(null));
        Assert.False(SlugRule.IsValid("a\n"));
    }

    [Fact]
    public void The_script_has_the_same_limits_and_builds_no_markup()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-slug.js");
        Assert.Contains($"var MAX = {SlugRule.MaxLength};", js);
        Assert.Contains($"var LEAD = '{SlugRule.Lead}';", js);
        Assert.DoesNotContain("createElement", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotMatch("https?://", js);
        Assert.Contains("PemsTemplate.clone('slug-note')", js);
        Assert.Contains("if (mine !== seq) return;", js);   // a late answer for an older slug is dropped
        Assert.Contains("isLocal(cfg.check.url)", js);       // only a local address is asked
        Assert.Contains("'f.' + encodeURIComponent(name) + '=eq:'", js);   // the data-source filters of the check (SCRUM-1252)
        Assert.Contains("filter('self', own)", js);          // an edited draft is not its own sibling
        Assert.Contains("slug-cases.json", Read("tools", "js-tests", "pems-slug.test.js"));
        foreach (var layout in new[] { "_Layout.cshtml", "_LayoutEmbed.cshtml" })
            Assert.Contains("pems-slug.js", Read("PEMS.Web", "Views", "Shared", layout));
    }

    [Fact]
    public void A_field_without_the_inputs_renders_as_before()
    {
        var plain = RawRender(Slug);
        Assert.DoesNotContain("data-pems-slug", plain);
        Assert.DoesNotContain("readonly", plain);
        Assert.DoesNotContain("dir=", plain);
        Assert.DoesNotContain("pems-field__help", plain);
        Assert.DoesNotContain("data-pems-template", plain);
        Assert.Equal(plain, RawRender(Slug with { SlugFrom = "", SlugFrozen = false, SlugCheck = null }));
        // not a text field: the inputs do nothing
        Assert.Equal(RawRender(Slug with { Kind = FieldKind.TextArea }), RawRender(Slug with { Kind = FieldKind.TextArea, SlugFrom = "nameEn", SlugFrozen = true }));
    }

    [Fact]
    public void A_draft_slug_follows_its_source_read_only_and_left_to_right()
    {
        var html = RawRender(Slug with { SlugFrom = "nameEn" });
        Assert.Matches("<input[^>]*name=\"slug\"[^>]*dir=\"ltr\"[^>]*data-pems-slug=\"[^\"]*\"[^>]*readonly", html);
        var cfg = SlugConfig(html);
        Assert.Equal("nameEn", (string)cfg["from"]!);
        Assert.False(cfg.ContainsKey("check"));
        Assert.DoesNotContain("data-pems-template", html);   // no check: no note
        Assert.DoesNotContain("pems-field__help", html);
    }

    [Fact]
    public void A_checked_slug_sends_its_scope_and_says_in_both_languages_when_it_is_taken()
    {
        var d = Slug with { SlugFrom = "nameEn", SlugCheck = new() { Url = "/d/slug-available?f.kind=eq:field", Scope = new Dictionary<string, string> { ["module"] = "moduleSlug", ["model"] = "model" } } };
        foreach (var culture in new[] { "en", "fa" })
        {
            var html = RawRender(d, culture);
            var cfg = SlugConfig(html);
            var check = cfg["check"]!.AsObject();
            Assert.Equal("/d/slug-available?f.kind=eq:field", (string)check["url"]!);
            Assert.Equal("moduleSlug", (string)check["scope"]!["module"]!);
            Assert.Equal("model", (string)check["scope"]!["model"]!);
            Assert.Equal(SlugTexts.Taken.Resolve(new CultureInfo(culture)), (string)check["taken"]!);
            Assert.Contains("data-pems-template=\"slug-note\"", html);
        }
        Assert.Contains("پیش‌تر", SlugTexts.Taken.Resolve(new CultureInfo("fa")));
        Assert.Contains("already used", SlugTexts.Taken.Resolve(new CultureInfo("en")));

        var own = T("{0} is taken; {1} is used", "{0} گرفته شده است؛ {1} به کار می‌رود");
        Assert.Equal("{0} is taken; {1} is used", (string)SlugConfig(RawRender(d with { SlugCheck = d.SlugCheck! with { Taken = own } }))["check"]!["taken"]!);
    }

    [Fact]
    public void A_published_slug_is_fixed_and_says_so_in_both_languages()
    {
        var d = Slug with { SlugFrom = "nameEn", SlugCheck = new() { Url = "/admin/slug-check" }, SlugFrozen = true };
        foreach (var culture in new[] { "en", "fa" })
        {
            var html = Render(d, culture, "work-orders");
            Assert.Matches("<input[^>]*name=\"slug\"[^>]*value=\"work-orders\"[^>]*readonly[^>]*aria-describedby=\"f-slug-help\"", html);
            Assert.Contains($"<div class=\"pems-field__help\" id=\"f-slug-help\">{SlugTexts.Frozen.Resolve(new CultureInfo(culture))}</div>", html);
            Assert.DoesNotContain("data-pems-slug", html);        // nothing follows a published slug
            Assert.DoesNotContain("data-pems-template", html);
        }
        Assert.Contains("ثابت", SlugTexts.Frozen.Resolve(new CultureInfo("fa")));
        Assert.Contains("fixed", SlugTexts.Frozen.Resolve(new CultureInfo("en")));

        // the field's own help comes first
        var help = Render(d with { HelpText = T("Used in addresses.", "در نشانی‌ها به کار می‌رود.") });
        Assert.Contains("Used in addresses. " + SlugTexts.Frozen.Resolve(new CultureInfo("en")), help);
    }

    [Fact]
    public void The_descriptor_reads_the_slug_inputs_from_a_json_definition()
    {
        var json = """{"name":"slug","label":{"en":"Slug","fa":"نامک"},"slugFrom":"nameEn","slugCheck":{"url":"/d/slug-available?f.kind=eq:model","scope":{"module":"module"},"taken":{"en":"{0} taken, {1} used","fa":"{0} گرفته شده، {1} به کار رفت"}},"slugFrozen":true}""";
        var d = JsonSerializer.Deserialize<FieldDescriptor>(json, PemsJson.Options)!;
        Assert.Equal("nameEn", d.SlugFrom);
        Assert.Equal("/d/slug-available?f.kind=eq:model", d.SlugCheck!.Url);
        Assert.Equal("module", d.SlugCheck.Scope!["module"]);
        Assert.True(d.SlugFrozen);
        Assert.True(SlugRule.IsSlugField(d));
    }
}
