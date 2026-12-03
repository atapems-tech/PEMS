using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.UI.Components;
using PEMS.UI.Manifest;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-55: the view types are one element with a configuration in the language of the request; the script builds all markup from registered templates; the options are checked by the manifest.</summary>
public sealed class DataViewTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    private static DataViewOptions Sample(string? view = null)
    {
        var node = ComponentSamples.Get("data-view")!.AsObject();
        if (view is not null) node["view"] = view;
        return System.Text.Json.JsonSerializer.Deserialize<DataViewOptions>(node.ToJsonString(), PEMS.UI.Abstractions.PemsJson.Options)!;
    }

    private static JsonObject Config(string html)
    {
        var start = html.IndexOf("data-config=\"", StringComparison.Ordinal) + "data-config=\"".Length;
        return (JsonObject)JsonNode.Parse(System.Net.WebUtility.HtmlDecode(html[start..html.IndexOf('"', start)]))!;
    }

    private static string Render(DataViewOptions o, string culture)
        => UiTestRenderer.Instance.RenderAsync("data-view", new Dictionary<string, object?> { ["Options"] = o }, new System.Globalization.CultureInfo(culture)).GetAwaiter().GetResult();

    [Theory]
    [InlineData("cards")]
    [InlineData("kanban")]
    [InlineData("calendar")]
    [InlineData("timeline")]
    [InlineData("gantt")]
    [InlineData("tree")]
    public void Each_view_type_is_one_element_named_by_its_type_with_its_configuration(string view)
    {
        var html = Render(Sample(view), "en");
        Assert.StartsWith($"<div class=\"pems-view pems-view--{view}\" id=\"tasks-board\" data-pems-view=\"\" data-config=\"", html);
        var cfg = Config(html);
        Assert.Equal(view, (string?)cfg["view"]);
        Assert.Equal("/Tasks/Grid", (string?)cfg["url"]);
        Assert.Equal("due", (string?)cfg["fields"]!["date"]);
        Assert.Equal("status", (string?)cfg["fields"]!["group"]);
        Assert.Equal(3, ((JsonArray)cfg["groups"]!).Count);
        Assert.Equal(6, (int)cfg["weekStart"]!);
    }

    [Fact]
    public void Texts_and_the_locale_follow_the_language_of_the_render()
    {
        var en = Config(Render(Sample(), "en"));
        var fa = Config(Render(Sample(), "fa"));
        Assert.Equal(("Today", "en"), (((string?)en["texts"]!["today"])!, (string?)en["locale"]));
        Assert.Equal(("امروز", "fa"), (((string?)fa["texts"]!["today"])!, (string?)fa["locale"]));
        Assert.Equal("In progress", (string?)en["groups"]![1]!["label"]);
        Assert.Equal("در حال انجام", (string?)fa["groups"]![1]!["label"]);
        Assert.Equal("{0}+ مورد دیگر", (string?)fa["texts"]!["moreItems"]);
    }

    [Fact]
    public void The_options_are_checked_by_the_manifest()
    {
        var catalog = new ComponentManifestCatalog(new PEMS.UI.Rendering.PemsComponentRegistry());
        var ok = ComponentSamples.Get("data-view")!.ToJsonString();
        Assert.True(catalog.Validate("data-view", ok).IsValid);
        var bad = JsonNode.Parse(ok)!.AsObject();
        bad["nonsense"] = 1;
        Assert.False(catalog.Validate("data-view", bad.ToJsonString()).IsValid);
        bad.Remove("nonsense"); bad.Remove("fields");
        Assert.False(catalog.Validate("data-view", bad.ToJsonString()).IsValid);   // the fields are required
    }

    [Fact]
    public void The_calendar_span_is_an_input_with_month_as_the_default_and_week_and_day_as_the_baseline_choices()
    {
        // SCRUM-927: the baseline maintenance calendar had Day, Week and Month; every other calendar keeps its month grid
        Assert.Null((string?)Config(Render(Sample(), "en"))["span"]);
        Assert.Equal("week", (string?)Config(Render(Sample() with { Span = "week" }, "en"))["span"]);
        var js = Read("PEMS.UI", "wwwroot", "pems-views.js");
        Assert.Contains("var calSpan = cfg.span === 'week' || cfg.span === 'day' ? cfg.span : 'month';", js);   // any other value is the month
        Assert.Contains("if (calSpan === 'month') return monthGrid();", js);
        Assert.Contains("anchor = addDays(anchor, n * (calSpan === 'week' ? 7 : 1));", js);                   // previous and next move by the span
        Assert.Contains("(anchor.getUTCDay() - cfg.weekStart + 7) % 7", js);                                     // the week starts on the configured day
        Assert.Contains("if (cfg.moveUrl && F.date) wireDay(cell);", js);                                       // drag to reschedule in every span
        var css = Read("PEMS.UI", "wwwroot", "pems-views.css");
        Assert.Contains(".pems-view__cal[data-span=\"day\"] .pems-view__cal-grid { grid-template-columns: minmax(0, 1fr); }", css);
    }

    [Fact]
    public void The_script_builds_markup_from_templates_reads_the_grid_endpoint_and_the_sheet_uses_logical_properties()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-views.js");
        Assert.DoesNotContain("createElement", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotMatch("https?://", js);
        var razor = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        foreach (var name in new[] { "dv-root", "dv-card", "dv-col", "dv-cal", "dv-cal-day", "dv-chip", "dv-tl-day", "dv-more", "dv-gantt", "dv-gantt-row", "dv-gantt-tick", "dv-gantt-handle", "dv-tree", "dv-tree-node" })
        {
            Assert.Contains("'" + name + "'", js);
            Assert.Contains($"data-pems-template=\"{name}\"", razor);
        }
        foreach (var feature in new[] { "range:", "RequestVerificationToken", "persian", "weekStart", "draggable", "altKey", "showGantt", "showTree", "aria-expanded", "setProperty('--from'", "MAX_DAYS", "wireBar", "pointerdown", "postSchedule", "start: start" }) Assert.Contains(feature, js);
        var css = Read("PEMS.UI", "wwwroot", "pems-views.css");
        Assert.DoesNotMatch(@"(margin|padding|border)-(left|right)\s*:|(?<![\w-])(left|right)\s*:", css);
        Assert.DoesNotMatch("#[0-9a-fA-F]{3,8}\\b", css);
        var layout = Read("PEMS.Web", "Views", "Shared", "_Layout.cshtml");
        Assert.Contains("pems-views.css", layout);
        Assert.True(layout.IndexOf("pems-template.js", StringComparison.Ordinal) < layout.IndexOf("pems-views.js", StringComparison.Ordinal));
    }

    [Fact]
    public void Flags_and_lanes_are_in_the_configuration_only_when_a_view_uses_them()
    {
        var plain = Config(Render(Sample("calendar"), "en"));
        Assert.Null(plain["flags"]);
        Assert.Null(plain["lanes"]);
        Assert.Null(plain["fields"]!["flags"]);

        var marked = Sample("calendar") with
        {
            Span = "week", Lanes = true,
            Fields = Sample("calendar").Fields with { Flags = "flags" },
            Flags = [new ViewFlag { Value = "overdue", Label = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Overdue"), ("fa", "معوق")), Tone = "danger", DayCount = PEMS.UI.Abstractions.TranslatableText.Of(("en", "{0} Overdue"), ("fa", "{0} معوق")) }]
        };
        var en = Config(Render(marked, "en"));
        Assert.True((bool)en["lanes"]!);
        Assert.Equal("flags", (string?)en["fields"]!["flags"]);
        Assert.Equal(("overdue", "Overdue", "danger", "{0} Overdue"), ((string?)en["flags"]![0]!["value"], (string?)en["flags"]![0]!["label"], (string?)en["flags"]![0]!["tone"], (string?)en["flags"]![0]!["dayCount"]));
        Assert.Equal("{0} معوق", (string?)Config(Render(marked, "fa"))["flags"]![0]!["dayCount"]);
    }

    [Fact]
    public void The_marks_counts_and_lanes_are_built_from_registered_templates()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-views.js");
        var templates = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        foreach (var name in new[] { "dv-flag", "dv-day-counts", "dv-day-count", "dv-lanes", "dv-lane-row", "dv-lane-head" })
        {
            Assert.Contains("tpl('" + name + "'", js);
            Assert.Contains("data-pems-template=\"" + name + "\"", templates);
        }
        Assert.Contains("{ to: lane }", js);
        Assert.DoesNotContain("innerHTML", js);
    }
}
