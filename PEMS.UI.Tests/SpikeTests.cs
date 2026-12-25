using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;
using PEMS.UI.Tests.Host;

namespace PEMS.UI.Tests;

/// <summary>
/// SCRUM-23 / plan row #319: the vertical slice behind ADR-0007. Each test is one criterion of the comparison
/// (antiforgery, descriptor rendering, RTL, offline, testability, render time).
/// </summary>
public sealed class SpikeTests(SpikeHost host, ITestOutputHelper output) : IClassFixture<SpikeHost>
{
    private static readonly Regex Ws = new(@"\s+", RegexOptions.Compiled);
    private static string Norm(string s) => Ws.Replace(s, " ").Replace("> <", "><").Trim();

    [Fact]
    public async Task Descriptor_form_works_with_the_request_token_passed_as_a_parameter()
    {
        var (html, token, cookie) = await host.GetFormAsync("/b/descriptor-form");
        Assert.NotEqual("", token);
        Assert.Contains("enctype=\"multipart/form-data\"", html);
        var response = await host.PostFormAsync("/b/descriptor-form", token, cookie,
            new Dictionary<string, string> { ["Name"] = "PT-9", ["Quantity"] = "2" }, file: new byte[10]);
        Assert.Equal("saved:PT-9:10", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Framework_AntiforgeryToken_component_inside_a_static_component_is_recorded()
    {
        // The plan names this as the known risk. The result is written to the test output and into ADR-0007.
        try
        {
            var response = await host.Client.GetAsync("/b/antiforgery-probe");
            var html = await response.Content.ReadAsStringAsync();
            output.WriteLine($"AntiforgeryToken component: HTTP {(int)response.StatusCode}, token input present: {html.Contains("__RequestVerificationToken")}");
        }
        catch (Exception ex)
        {
            output.WriteLine($"AntiforgeryToken component: throws {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
        }
    }

    [Fact]
    public async Task Framework_AntiforgeryToken_component_outside_a_request_is_recorded()
    {
        try
        {
            var renderer = host.Services.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
            var html = await renderer.RenderAsync<AntiforgeryProbe>(new Dictionary<string, object?>());
            output.WriteLine($"AntiforgeryToken component outside a request: renders, token input present: {html.Contains("__RequestVerificationToken")}");
        }
        catch (Exception ex)
        {
            output.WriteLine($"AntiforgeryToken component outside a request: throws {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
        }
    }

    [Fact]
    public async Task A_value_of_a_date_field_uses_the_html_date_format()
    {
        var renderer = host.Services.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
        var field = await renderer.RenderAsync("field", new Dictionary<string, object?>
        {
            ["Descriptor"] = new FieldDescriptor { Name = "Due", Label = "Due", Kind = FieldKind.Date }, ["Value"] = "2026-10-27"
        });
        Assert.Contains("type=\"date\"", field);
        Assert.Contains("value=\"2026-10-27\"", field);
    }

    [Fact]
    public async Task The_same_table_renders_identically_from_an_mvc_view_and_standalone_without_a_request()
    {
        var renderer = host.Services.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
        var standalone = await renderer.RenderAsync("table", new Dictionary<string, object?>
        {
            ["View"] = SpikeData.Table, ["Rows"] = SpikeData.Rows(1000)
        });
        var fromMvc = await host.Client.GetStringAsync("/b/table");
        Assert.Equal(Norm(standalone), Norm(fromMvc));
    }

    // ---- RTL and offline
    [Fact]
    public async Task Markup_and_stylesheet_are_direction_neutral_and_offline()
    {
        var html = await host.Client.GetStringAsync("/b/table") + (await host.GetFormAsync("/b/descriptor-form")).Html;
        Assert.DoesNotContain("style=", html);
        Assert.DoesNotMatch(@"class=""[^""]*\b(left|right|float-)", html);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);

        var css = await File.ReadAllTextAsync(FindFile("PEMS.UI/wwwroot/pems-ui.css"));
        Assert.DoesNotMatch(@"(margin|padding|border)-(left|right)|(^|[\s;{])(left|right)\s*:|text-align\s*:\s*(left|right)|float\s*:", css);
        Assert.DoesNotContain("url(", css);
        Assert.DoesNotContain("http", css);
        Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b", css);           // tokens only, no hex colours
    }

    [Fact]
    public async Task Token_file_is_offline_and_has_no_rules_only_custom_properties()
    {
        var css = await File.ReadAllTextAsync(FindFile("PEMS.UI/wwwroot/tokens.css"));
        Assert.DoesNotContain("url(", css);
        Assert.DoesNotContain("@import", css);
        Assert.DoesNotContain("http", css);
        Assert.Contains(":root {", css);
        Assert.Contains(":root[data-theme=\"dark\"] {", css);
        Assert.Contains("--pems-primary:", css);
    }

    // ---- testability
    [Fact]
    public void Component_state_is_plain_csharp_and_testable_without_rendering()
    {
        var button = ButtonState.From(new ButtonOptions { Label = "Save", Tone = Tone.Danger, Size = Size.Small, Href = "/x", Skin = ComponentSkin.Pems });
        Assert.Equal("pems-btn pems-btn--danger pems-btn--small", button.Css);
        Assert.True(button.AsLink);
        Assert.False(ButtonState.From(new ButtonOptions { Label = "Save", Href = "/x", Disabled = true, Skin = ComponentSkin.Pems }).AsLink);

        var field = FieldState.From(new FieldDescriptor { Name = "Items[0].Name", Label = "Name", HelpText = "h" }, hasError: true);
        Assert.Equal("f-Items-0--Name", field.Id);
        Assert.Equal("f-Items-0--Name-error", field.DescribedBy);
        Assert.True(field.Invalid);
    }

    // ---- render time (numbers go into ADR-0007)
    [Fact]
    public async Task Render_time_of_a_1000_row_table()
    {
        var renderer = host.Services.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
        var rows = SpikeData.Rows(1000);
        var p = new Dictionary<string, object?> { ["View"] = SpikeData.Table, ["Rows"] = rows };

        var results = new (string Name, double Ms, int Bytes)[]
        {
            await Measure("B standalone, rows in one component", async () => await renderer.RenderAsync<PemsTable>(p)),
            await Measure("B MVC request, rows in one component", async () => await host.Client.GetStringAsync("/b/table")),
        };
        output.WriteLine("| Case (1,000 rows x 6 columns) | median ms | html bytes |");
        output.WriteLine("|---|---|---|");
        foreach (var r in results) output.WriteLine($"| {r.Name} | {r.Ms:0.0} | {r.Bytes:N0} |");
        Assert.All(results, r => Assert.True(r.Bytes > 100_000));
    }

    private static async Task<(string, double, int)> Measure(string name, Func<Task<string>> render)
    {
        string last = "";
        for (var i = 0; i < 5; i++) last = await render();            // warm-up (JIT, caches)
        var times = new List<double>();
        for (var i = 0; i < 25; i++)
        {
            var sw = Stopwatch.StartNew();
            last = await render();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        return (name, times[times.Count / 2], last.Length);
    }

    private static string FindFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        return dir is null ? throw new FileNotFoundException(relative) : Path.Combine(dir.FullName, relative);
    }
}
