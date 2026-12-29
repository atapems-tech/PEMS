using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1370: the definitions of PEMS.Web/AcceptedPages: valid as every stored one, drawn without the store, filled only with data, and never sending a password or a secret back.</summary>
public sealed class CodePagesTests
{
    private sealed class Any : Controller { }

    private static Any Host() => new() { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    public static TheoryData<string> Pages()
    {
        var pages = new TheoryData<string>();
        foreach (var page in CodeDefinitions.Instance.All.Where(d => d.Kind == "page")) pages.Add(page.Key);
        return pages;
    }

    [Fact]
    public void Every_file_of_the_folder_is_valid_for_its_kind()
    {
        var registry = new PemsComponentRegistry();
        var kinds = new IDefinitionPart[] { new LayoutDefinitionPart(), new PageDefinitionPart(registry, new ComponentManifestCatalog(registry)), new ScreenDefinitionKind() };
        var limits = new DefinitionLimits();
        foreach (var (name, json) in CodeDefinitions.Files())
        {
            var file = JsonNode.Parse(json)!;
            var errors = kinds.Single(k => k.Key == (string?)file["kind"]).Validate(file["payload"]!.ToJsonString(), limits);
            Assert.True(errors.Count == 0, name + ": " + string.Join("; ", errors.Select(e => e.Pointer + " " + e.Message)));
        }
        foreach (var held in CodeDefinitions.Instance.All)
        {
            var errors = kinds.Single(k => k.Key == held.Kind).Validate(held.PayloadJson, limits);
            Assert.True(errors.Count == 0, held.Key + ": " + string.Join("; ", errors.Select(e => e.Pointer + " " + e.Message)));
        }
    }

    [Theory, MemberData(nameof(Pages))]
    public async Task Every_page_draws_in_both_languages_while_the_store_throws(string page)
    {
        foreach (var culture in new[] { "fa", "en" })
        {
            var html = CodePagesRig.Html(await CodePagesRig.In(culture, () => CodePagesRig.Pages().ShowAsync(Host(), page)));
            Assert.False(string.IsNullOrWhiteSpace(html));
            Assert.DoesNotContain("{{", html);
            if (culture == "en") Assert.DoesNotMatch(@"\p{IsArabic}", html.Replace("زبان", ""));      // the label of the language choice names both languages
        }
    }

    [Theory, MemberData(nameof(Pages))]
    public async Task Every_form_carries_the_antiforgery_token(string page)
    {
        var html = CodePagesRig.Html(await CodePagesRig.Pages().ShowAsync(Host(), page));
        Assert.Equal(Regex.Count(html, "<form "), Regex.Count(html, Regex.Escape(CodePagesRig.RequestToken)));
    }

    [Theory, MemberData(nameof(Pages))]
    public async Task A_password_or_secret_given_to_a_page_is_not_in_its_answer(string page)
    {
        var fields = (JsonNode.Parse((await CodeDefinitions.Instance.GetPublishedAsync("page", page))!.PayloadJson)!["regions"]!.AsObject().SelectMany(r => r.Value!.AsArray())
            .SelectMany(p => p!["inputs"]?["definition"]?["fields"]?.AsArray() ?? [])).ToList();
        var hidden = fields.Where(f => (string?)f!["kind"] == "password" || f["secret"] is not null).Select(f => (string)f!["name"]!).ToList();
        var html = CodePagesRig.Html(await CodePagesRig.Pages().ShowAsync(Host(), page, new CodePageData { Fields = fields.ToDictionary(f => (string)f!["name"]!, f => (string?)("typed-" + f!["name"])) }));
        foreach (var name in hidden) Assert.DoesNotContain("typed-" + name, html);
    }

    [Fact]
    public async Task A_given_text_is_shown_as_it_is_typed_never_read_as_a_placeholder()
    {
        var data = new CodePageData { Fields = new Dictionary<string, string?> { ["UserName"] = "{{params.here}}<b>" }, Values = new Dictionary<string, string?> { ["here"] = "/Account/Login?returnUrl=%7B%7Bparams.x%7D%7D" } };
        var html = CodePagesRig.Html(await CodePagesRig.Pages().ShowAsync(Host(), "sign-in", data));
        Assert.Contains("value=\"{{params.here}}<b>\"", html);
    }

    [Fact]
    public async Task Only_the_declared_fields_of_a_post_are_read_and_what_the_form_refuses_is_a_model_error()
    {
        var state = new ModelStateDictionary();
        var posted = await CodePagesRig.In("en", () => CodePagesRig.Pages().ReadAsync("change-password",
            CodePagesRig.Post(("CurrentPassword", " with space "), ("NewPassword", "short"), ("ConfirmPassword", "other"), ("IsAdmin", "true")), state));
        Assert.Equal([ "ConfirmPassword", "CurrentPassword", "NewPassword" ], posted.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(" with space ", posted["CurrentPassword"]);
        Assert.Equal([ "ConfirmPassword" ], state.Keys);   // the length of a password is the configured one, which the account service asks
        Assert.Equal("The new password and its confirmation do not match.", state["ConfirmPassword"]!.Errors[0].ErrorMessage);
    }

    [Theory]
    [InlineData("card", "en", "Engineering Command Center")]
    [InlineData("showcase", "fa", "مرکز فرماندهی مهندسی")]
    public async Task The_frame_stands_around_the_page_in_both_languages(string frame, string culture, string footer)
    {
        var html = System.Net.WebUtility.HtmlDecode((await CodePagesRig.In(culture, () =>
            CodePagesRig.Pages().FrameAsync(frame, new Microsoft.AspNetCore.Html.HtmlString("<b>the page</b>")))).ToString());
        Assert.Matches("<div class=\"auth-card[^\"]*\"><b>the page</b></div>", html);
        Assert.Contains($"© {DateTime.Now.Year} PEMS — {footer}", html);
        Assert.Contains("PEMS</", html);
    }

    [Fact]
    public async Task The_store_of_the_folder_holds_only_the_folder_and_an_unknown_page_is_an_error()
    {
        Assert.Null(await CodeDefinitions.Instance.GetPublishedAsync("page", "../appsettings"));
        Assert.Null(await CodeDefinitions.Instance.GetPublishedAsync("model", "core.employee"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => CodePagesRig.Pages().ShowAsync(Host(), "admin-home"));
    }

    [Fact]
    public void A_broken_file_is_an_error_at_the_first_read()
        => Assert.ThrowsAny<JsonException>(() => new CodeDefinitions(["""{"kind":"screen","key":"core.x","payload":{"screen":{"module":"core"},"nothing":{}}}"""]));

    [Theory]
    [InlineData("\"card\"", true)]
    [InlineData("\"showcase\"", true)]
    [InlineData("\"other\"", false)]
    [InlineData("1", false)]
    public void The_frame_of_a_page_is_one_of_the_known_frames(string frame, bool valid)
    {
        var registry = new PemsComponentRegistry();
        var errors = new PageDefinitionPart(registry, new ComponentManifestCatalog(registry)).Validate($$$"""{"layout":"x","frame":{{{frame}}},"regions":{"main":[]}}""", new DefinitionLimits());
        Assert.Equal(valid, errors.All(e => e.Pointer != "/frame"));
    }
}
