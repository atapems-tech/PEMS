using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;

namespace PEMS.UI.Tests;

/// <summary>
/// The shared dialog script (pems-dialog.js) is loaded once by the layout, its texts are inputs from the layout, and it stays free of inline handlers.
/// </summary>
public sealed class ConfirmScriptTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    [Fact]
    public void The_layout_loads_the_script_once_after_the_shared_helpers_and_carries_the_texts()
    {
        var html = Read("PEMS.Web", "Views", "Shared", "_Layout.cshtml");
        var scripts = Regex.Matches(html, @"_content/PEMS\.UI/(pems-[\w-]+\.js)").Select(m => m.Groups[1].Value).ToList();
        Assert.Single(scripts, "pems-dialog.js");
        Assert.Equal("pems-dom.js", scripts.First(name => name != "pems-sidebar.js"));   // every other script takes its helpers when it runs; the sidebar needs none
        foreach (var name in new[] { "title", "ok", "cancel" }) Assert.Contains($"data-pems-confirm-{name}=\"@T(\"confirm.{name}\")\"", html);
    }

    /// <summary>The frame of a page asks for its words by key: every one of them is an engine text, which has both languages.</summary>
    [Theory]
    [InlineData("_Layout.cshtml", 20)]
    [InlineData("_Shell.cshtml", 20)]
    public void Every_text_of_the_frame_is_an_engine_text(string view, int least)
    {
        var keys = Regex.Matches(Read("PEMS.Web", "Views", "Shared", view), @"@T\(""([\w.]+)""\)").Select(m => m.Groups[1].Value).ToList();
        Assert.True(keys.Count >= least);
        Assert.Empty(keys.Where(key => DefaultTexts.Shipped(key) is null));
    }

    [Theory]
    [InlineData("webauthn.js", "passkey.")]
    [InlineData("pems-form-stepup.js", "passkey.")]
    public void The_security_key_scripts_say_only_what_the_page_hands_them(string script, string prefix)
    {
        var js = Read("PEMS.Web", "wwwroot", "js", script);
        Assert.DoesNotContain("e.message", js);
        var asked = Regex.Matches(js, @"passkeyText\(""(\w+)""\)").Select(m => prefix + m.Groups[1].Value).ToList();
        Assert.NotEmpty(asked);
        Assert.Empty(asked.Where(key => DefaultTexts.Shipped(key) is null));
    }

    [Fact]
    public void The_script_asks_before_a_click_or_a_submit_and_exposes_a_promise_api()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-dialog.js");
        Assert.Contains("data-pems-confirm", js);
        Assert.Contains("addEventListener('click'", js);
        Assert.Contains("addEventListener('submit'", js);
        Assert.Contains("requestSubmit", js);
        Assert.Contains("window.PemsDialog", js);
        Assert.DoesNotContain("window.confirm", js);
        Assert.DoesNotContain("onclick=", js);
    }

    [Fact]
    public void No_view_asks_with_the_browser_confirm_dialog_in_a_simple_inline_handler()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(Root(), "PEMS.Web"), "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"on(click|submit)=""return confirm\('"))
            .Select(f => Path.GetRelativePath(Root(), f)).ToList();
        Assert.True(offenders.Count == 0, "Use data-pems-confirm=\"text\" instead of an inline confirm in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void The_script_checks_a_required_field_before_it_asks()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-dialog.js");
        Assert.Contains("data-pems-require", js);
        Assert.Contains("is-invalid", js);
        // blank confirm text means no question (a view may pass an empty attribute)
        Assert.Contains("if (!node.getAttribute('data-pems-confirm')) return;", js);
    }

    [Fact]
    public void No_script_of_the_web_project_uses_the_browser_confirm_dialog()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(Root(), "PEMS.Web", "wwwroot", "js"), "*.js", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"(?<![\w.])confirm\(|window\.confirm\("))
            .Select(f => Path.GetRelativePath(Root(), f)).ToList();
        Assert.True(offenders.Count == 0, "Use data-pems-confirm or window.PemsDialog.confirm in: " + string.Join(", ", offenders));
    }

    // ---- SCRUM-467: the one client error script (fetch wrapper, toast, global capture)
    private static readonly string[] ErrorKeys = { "Generic", "Offline", "Timeout", "SignIn", "Forbidden", "NotFound", "Conflict", "Invalid", "TooMany", "Unavailable", "Server", "Reference", "Copy", "Copied", "Close" };

    [Fact]
    public void The_layout_loads_the_error_script_and_style_once_and_carry_every_text()
    {
        var html = Read("PEMS.Web", "Views", "Shared", "_Layout.cshtml");
        Assert.Equal(1, Regex.Matches(html, Regex.Escape("_content/PEMS.UI/pems-errors.js")).Count);
        Assert.Equal(1, Regex.Matches(html, Regex.Escape("_content/PEMS.UI/pems-errors.css")).Count);
        foreach (var key in ErrorKeys) Assert.Contains($"=\"@T(\"error.{char.ToLowerInvariant(key[0]) + key[1..]}\")\"", html);
    }

    [Theory]
    [InlineData("SharedResource.resx")]
    [InlineData("SharedResource.fa.resx")]
    public void The_error_texts_exist_in_both_languages(string resource)
    {
        var xml = Read("PEMS.Web", "Resources", resource);
        foreach (var key in ErrorKeys) Assert.Contains($"name=\"Err_{key}\"", xml);
    }

    [Fact]
    public void The_error_script_wraps_fetch_reads_problem_json_and_the_trace_id_and_retries_only_safe_requests()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-errors.js");
        Assert.Contains("window.PemsFetch", js);
        Assert.Contains("X-Trace-Id", js);
        Assert.Contains("RequestVerificationToken", js);
        Assert.Contains("AbortController", js);
        Assert.Contains("pagehide", js);
        Assert.Contains("unhandledrejection", js);
        Assert.Contains("/^(GET|HEAD)$/", js);              // retry is for idempotent verbs only
        Assert.Contains("role=\"alert\"", Read("PEMS.UI", "Components", "PemsScriptTemplates.razor"));   // the toast template is announced to assistive technology (SCRUM-512)
        Assert.DoesNotContain("innerHTML", js);              // messages and references are text, never markup
        Assert.DoesNotContain("alert(", js.Replace("role', 'alert'", ""));
        Assert.DoesNotContain("onclick=", js);
        var css = Read("PEMS.UI", "wwwroot", "pems-errors.css");
        Assert.DoesNotContain("#", css.Replace("/* PEMS.UI client error toast (SCRUM-467)", ""));   // tokens only, no literal colours
        Assert.DoesNotMatch(@"(^|[^-a-z])(left|right)\s*:|margin-(left|right)|padding-(left|right)", css);
    }

}
