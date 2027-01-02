using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>
/// SCRUM-580, SCRUM-1222: a file field with an uploader (<see cref="FieldDescriptor.Upload"/>) is a real file input with its configuration in the language of the request;
/// the script builds its markup from templates. The standalone pems-uploader is no longer registered.
/// </summary>
public sealed class UploaderTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    private static FieldDescriptor Import() => new()
    {
        Name = "file", Label = TranslatableText.Of(("en", "Workbook"), ("fa", "کارپوشه")), Kind = FieldKind.File, Accept = ".xlsx,.xlsm", Required = true,
        Upload = new() { MaxMb = 25 }
    };

    private static string Render(FieldDescriptor field, string culture)
        => UiTestRenderer.Instance.RenderAsync<PemsField>(new Dictionary<string, object?> { [nameof(PemsField.Descriptor)] = field }, new CultureInfo(culture)).GetAwaiter().GetResult();

    private static JsonObject Config(string html)
    {
        var start = html.IndexOf("data-config=\"", StringComparison.Ordinal) + "data-config=\"".Length;
        return (JsonObject)JsonNode.Parse(System.Net.WebUtility.HtmlDecode(html[start..html.IndexOf('"', start)]))!;
    }

    [Fact]
    public void It_writes_a_real_file_input_that_posts_with_the_form()
    {
        var html = Render(Import(), "en");
        Assert.Contains("<div class=\"pems-upload\" data-pems-upload", html);
        Assert.Contains("type=\"file\"", html);
        Assert.Contains("name=\"file\"", html);
        Assert.Contains("accept=\".xlsx,.xlsm\"", html);
        Assert.Contains("required", html);
        Assert.DoesNotContain(" multiple", html);
        Assert.Contains(" multiple", Render(Import() with { Multiple = true }, "en"));
    }

    [Fact]
    public void The_configuration_carries_the_limit_the_types_and_the_texts_of_the_request_language()
    {
        var en = Config(Render(Import(), "en"));
        var fa = Config(Render(Import(), "fa"));
        Assert.Equal(25L * 1024 * 1024, (long)en["maxBytes"]!);
        Assert.Equal(25, (int)en["maxMb"]!);
        Assert.Equal(".xlsx,.xlsm", (string?)en["accept"]);
        Assert.Equal("choose", (string?)en["texts"]!["choose"]);
        Assert.Equal("انتخاب کنید", (string?)fa["texts"]!["choose"]);
        Assert.Contains("{1} MB", (string?)en["texts"]!["tooBig"]);
    }

    [Fact]
    public void Without_a_limit_the_configuration_has_none_and_the_definition_texts_win_over_the_defaults()
    {
        var cfg = Config(Render(Import() with { Upload = new() { Choose = TranslatableText.Of(("en", "Browse"), ("fa", "مرور")) } }, "en"));
        Assert.Null(cfg["maxBytes"]);
        Assert.Equal("Browse", (string?)cfg["texts"]!["choose"]);
        Assert.Null(cfg["piecesTo"]);
    }

    [Fact]
    public void A_file_that_goes_in_pieces_has_its_address_and_no_limit()
    {
        var cfg = Config(Render(Import() with { Upload = new() { PiecesTo = "/updates/file" } }, "fa"));
        Assert.Equal("/updates/file", (string?)cfg["piecesTo"]);
        Assert.Null(cfg["maxBytes"]);
        Assert.NotNull(cfg["texts"]!["notSent"]);
    }

    [Fact]
    public void A_file_field_without_an_uploader_is_unchanged_and_the_standalone_control_is_gone()
    {
        var html = Render(Import() with { Upload = null }, "en");
        Assert.Contains("type=\"file\"", html);
        Assert.DoesNotContain("data-pems-upload", html);
        Assert.DoesNotContain("uploader", new PEMS.UI.Rendering.PemsComponentRegistry().Keys);
        Assert.DoesNotContain("pems-uploader\")]", Read("PEMS.UI", "TagHelpers", "PemsGridTagHelpers.cs"));
    }

    [Fact]
    public void The_script_builds_markup_from_templates_checks_size_and_type_and_the_sheet_uses_logical_properties()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-upload.js");
        Assert.DoesNotContain("createElement", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotMatch("https?://", js);
        var razor = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        foreach (var name in new[] { "up-root", "up-file" })
        {
            Assert.Contains("'" + name + "'", js);
            Assert.Contains($"data-pems-template=\"{name}\"", razor);
        }
        foreach (var feature in new[] { "setCustomValidity", "DataTransfer", "dragover", "drop", "maxBytes", "wrongType" }) Assert.Contains(feature, js);
        var css = Read("PEMS.UI", "wwwroot", "pems-views.css");
        Assert.DoesNotMatch(@"(margin|padding|border)-(left|right)\s*:|(?<![\w-])(left|right)\s*:", css);
        var layout = Read("PEMS.Web", "Views", "Shared", "_Layout.cshtml");
        Assert.True(layout.IndexOf("pems-template.js", StringComparison.Ordinal) < layout.IndexOf("pems-upload.js", StringComparison.Ordinal));
    }

    [Fact]
    public void No_view_places_a_file_input_by_hand_except_the_registered_exceptions()
    {
        // the hidden inputs a page script drives itself (DCC register, letter compose) are the only exceptions
        var views = Directory.GetFiles(Path.Combine(Root(), "PEMS.Web"), "*.cshtml", SearchOption.AllDirectories);
        var offenders = views.SelectMany(f => File.ReadLines(f).Select((l, i) => (f, l, i)))
            .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.l, "<(pems-input|input)\\b[^>]*\\btype=\"file\"") && !x.l.Contains("hidden"))
            .Select(x => Path.GetRelativePath(Root(), x.f) + ":" + (x.i + 1)).ToList();
        Assert.True(offenders.Count == 0, "use a pems-field of kind File with an uploader (upload): " + string.Join(", ", offenders));
    }
}
