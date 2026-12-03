using System.Globalization;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-889: the reusable options that bring baseline screens back: the tone of a hero badge by value, the second line and the marks of a stepper stage.</summary>
public sealed class RebaseliningOptionsTests
{
    private static Task<string> Render(string key, object options) =>
        UiTestRenderer.Instance.RenderAsync(key, new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo("en"));

    private static RecordViewOptions Record(string status, IReadOnlyDictionary<string, string>? tones) => new()
    {
        Fields = [],
        Values = new Dictionary<string, string?> { ["documentNo"] = "DOC-1", ["status"] = status },
        Hero = new RecordHeroOptions
        {
            TitleKey = "documentNo",
            Badges = [new RecordHeroBadge { Key = "status", Tones = tones }]
        }
    };

    [Theory]
    [InlineData("Approved", "pems-ws-pill--success")]
    [InlineData("Rejected", "pems-ws-pill--danger")]
    [InlineData("Draft", "pems-ws-pill--neutral")]
    public async Task A_hero_badge_takes_its_tone_from_the_map_by_value_and_the_default_tone_otherwise(string status, string expected)
    {
        var html = await Render("record-view", Record(status, new Dictionary<string, string> { ["Approved"] = "success", ["Rejected"] = "danger" }));
        Assert.Contains(expected, html);
    }

    [Fact]
    public async Task A_hero_badge_without_a_map_keeps_its_one_tone()
    {
        var html = await Render("record-view", Record("Approved", null));
        Assert.Contains("pems-ws-pill--neutral", html);
        Assert.DoesNotContain("pems-ws-pill--success", html);
    }

    [Fact]
    public async Task A_hero_badge_with_no_value_is_not_drawn()
    {
        var html = await Render("record-view", Record("", new Dictionary<string, string> { [""] = "success" }));
        Assert.DoesNotContain("pems-ws-pill", html);
    }

    private static StepperOptions Stages(string? type) => new()
    {
        Type = type,
        Label = TranslatableText.Of(("en", "Stages")),
        Steps =
        [
            new Step { Label = TranslatableText.Of(("en", "Draft")), State = StepState.Done },
            new Step { Label = TranslatableText.Of(("en", "Check")), State = StepState.Current }
        ]
    };

    [Fact]
    public async Task A_stepper_without_a_type_keeps_its_baseline_markup()
    {
        // Typed Baseline 2026-12-02: a look is behind a general type, so every other stepper (work order details) is unchanged
        var html = await Render("stepper", Stages(null));
        Assert.Contains("<span class=\"pems-stepper__mark\" aria-hidden=\"true\"></span>", html);
        Assert.DoesNotContain("pems-stepper__text", html);
        Assert.DoesNotContain("bi-check-lg", html);
        Assert.DoesNotContain("data-pems-type", html);
        var unknown = await Render("stepper", Stages("outline"));
        Assert.DoesNotContain("bi-check-lg", unknown);
        Assert.Contains("data-pems-type=\"outline\"", unknown);
    }

    [Fact]
    public async Task A_stepper_stage_shows_its_detail_under_the_label_and_a_mark_by_state()
    {
        var o = new StepperOptions
        {
            Type = "icons",
            Label = TranslatableText.Of(("en", "Stages")),
            Steps =
            [
                new Step { Label = TranslatableText.Of(("en", "Draft")), Detail = TranslatableText.Of(("en", "Engineer")), State = StepState.Done },
                new Step { Label = TranslatableText.Of(("en", "Check")), State = StepState.Current },
                new Step { Label = TranslatableText.Of(("en", "Approve")), State = StepState.Rejected },
                new Step { Label = TranslatableText.Of(("en", "Issue")) }
            ]
        };
        var html = await Render("stepper", o);
        Assert.Contains("<span class=\"pems-stepper__detail\">Engineer</span>", html);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(html, "pems-stepper__detail").Count);
        Assert.Contains("bi-check-lg", html);
        Assert.Contains("bi-arrow-right-short", html);
        Assert.Contains("bi-x-lg", html);
        Assert.Contains("data-pems-type=\"icons\"", html);
        Assert.True(StepperTypes.Of("icons").Marks);
        Assert.False(StepperTypes.Of(null).Marks);
        Assert.False(StepperTypes.Of("vdr-details").Marks);   // never a screen name
    }

    [Fact]
    public void The_stepper_marks_style_is_scoped_to_its_type()
    {
        var css = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-ui.css"));
        Assert.DoesNotContain("\n.pems-stepper__list { flex-wrap: nowrap", css.Replace("\r\n", "\n"));
        Assert.Contains(".pems-stepper[data-pems-type=\"icons\"] .pems-stepper__list", css);
        var grid = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-grid.css"));
        Assert.DoesNotContain("\n.pems-grid--action-bar { position: relative; z-index: 20; }", grid.Replace("\r\n", "\n"));
        Assert.Contains(".pems-grid--action-bar[data-pems-type=\"toolbar\"]", grid);
    }

    [Fact]
    public async Task A_stepper_orientation_is_a_declared_input_and_the_baseline_row_is_the_default()
    {
        // SCRUM-938 S-03: the vertical stepper was a rule for any stepper inside an aside; it is now orientation "vertical", with any type
        Assert.DoesNotContain("data-pems-orientation", await Render("stepper", Stages(null)));
        var vertical = await Render("stepper", Stages("icons") with { Orientation = "vertical" });
        Assert.Contains("data-pems-type=\"icons\" data-pems-orientation=\"vertical\"", vertical);
        var css = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-ui.css")).Replace("
", "
");
        Assert.Contains(".pems-stepper[data-pems-orientation=\"vertical\"] .pems-stepper__list", css);
        Assert.DoesNotContain("
aside .pems-stepper__list", css);
    }

    [Fact]
    public void The_SCRUM_846_restyle_is_scoped_to_its_types_and_the_baseline_rules_are_the_default()
    {
        // SCRUM-938 S-01, S-05, F-03: no unscoped restyle rule changes a screen that did not choose a type
        var css = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-ui.css")).Replace("
", "
");
        Assert.Contains("
.pems-tabs__tab { padding-block: .5rem;", css);   // the baseline tab
        foreach (var unscoped in new[] { "
.pems-tabs__tab {
", "
.pems-tabs__list {
", "
.pems-content-blocks a", "
.pems-content-blocks {
", "
.pems-page-filters {
",
                     "
.pems-record-view {
", "
.pems-stepper {
", "
.pems-grid--single-row {", "
.pems-grid--single-row .", "
aside .pems-grid--single-row .pems-grid__row", "
.pems-file-preview__bar {
" })
            Assert.DoesNotContain(unscoped, css);
        foreach (var typed in new[] { ".pems-tabs[data-pems-type=\"minimal\"] .pems-tabs__tab", ".pems-content-blocks[data-pems-type=\"strip\"]", ".pems-page-filters[data-pems-type=\"minimal\"]",
                     ".pems-record-view[data-pems-type=\"minimal\"]", ".pems-stepper[data-pems-type=\"icons\"] .pems-stepper__mark", ".pems-grid--single-row[data-pems-type=\"minimal\"]",
                     "aside .pems-grid--single-row[data-pems-type=\"toolbar\"]", ".pems-file-preview[data-pems-type=\"minimal\"]" })
            Assert.Contains(typed, css);
        Assert.Contains("
.pems-tabs__tab[data-count]::after", css);   // the counter badge itself styles every look; the counter is opt-in
        var grid = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-grid.js"));
        Assert.Contains("getAttribute('data-show-count') === '1'", grid);
        Assert.DoesNotContain("data-hide-count", grid);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PEMS.UI", "PEMS.UI.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static RecordViewOptions WithNotice(string? note, string canUnfreeze) => new()
    {
        Fields = [],
        Values = new Dictionary<string, string?> { ["documentNo"] = "DOC-1", ["id"] = "7", ["frozenNote"] = note, ["canUnfreeze"] = canUnfreeze },
        Hero = new RecordHeroOptions
        {
            TitleKey = "documentNo",
            Notices =
            [
                new RecordNotice
                {
                    Key = "frozenNote",
                    Tone = "warning",
                    Prefix = TranslatableText.Of(("en", "Frozen:")),
                    Actions = [new RecordHeroAction { Label = TranslatableText.Of(("en", "Unfreeze")), Href = "/f/unfreeze?id={{id}}", Modal = true, When = "canUnfreeze" }]
                }
            ]
        }
    };

    [Fact]
    public async Task A_hero_notice_shows_the_text_of_its_record_property_with_its_prefix_tone_and_action()
    {
        var html = await Render("record-view", WithNotice("Revision 03 is frozen", "true"));
        Assert.Contains("pems-ws-notice pems-ws-notice--warning", html);
        Assert.Matches(@"<strong>Frozen:\s*</strong>", html);
        Assert.Contains("Revision 03 is frozen", html);
        Assert.Contains("href=\"/f/unfreeze?id=7\"", html);
        Assert.Contains("data-pems-modal=\"1\"", html);
    }

    [Fact]
    public async Task A_hero_notice_with_no_value_is_not_drawn_and_an_action_whose_when_property_is_not_true_is_left_out()
    {
        Assert.DoesNotContain("pems-ws-notice", await Render("record-view", WithNotice(null, "true")));
        var html = await Render("record-view", WithNotice("Frozen", "false"));
        Assert.Contains("pems-ws-notice", html);
        Assert.DoesNotContain("/f/unfreeze", html);
    }

    private static RecordField Field(string key, string label, string? section = null, string? icon = null) =>
        new() { Key = key, Label = TranslatableText.Of(("en", label)), Section = section is null ? null : TranslatableText.Of(("en", section)), SectionIcon = icon };

    [Fact]
    public async Task Fields_with_a_section_are_drawn_in_groups_under_their_heading_with_the_icon_of_the_first()
    {
        var o = new RecordViewOptions
        {
            Fields = [Field("a", "A", "Identification", "bi-card-list"), Field("b", "B", "Identification"), Field("c", "C", "Approval"), Field("d", "D")],
            Values = new Dictionary<string, string?> { ["a"] = "1", ["b"] = "2", ["c"] = "3", ["d"] = "4" }
        };
        var html = await Render("record-view", o);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "<section class=\"pems-info-section\"").Count);
        Assert.Contains("bi-card-list", html);
        Assert.Contains("Identification", html);
        Assert.Contains("Approval", html);
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(html, "pems-info__label").Count);
    }

    [Fact]
    public async Task Fields_without_a_section_keep_the_plain_list()
    {
        var o = new RecordViewOptions { Fields = [Field("a", "A"), Field("b", "B")], Values = new Dictionary<string, string?> { ["a"] = "1", ["b"] = "2" } };
        var html = await Render("record-view", o);
        Assert.DoesNotContain("pems-info-section", html);
        Assert.StartsWith("<dl class=\"pems-info", html);
    }
    [Fact]
    public async Task A_notice_with_a_fixed_text_shows_only_while_its_when_property_is_true_also_without_a_hero()
    {
        // R4 of the Typed Baseline: the baseline "Email is off" note of a settings record
        RecordViewOptions Off(string emailOff) => new()
        {
            Fields = [new RecordField { Key = "name", Label = "Name" }],
            Values = new Dictionary<string, string?> { ["name"] = "Hamid", ["emailOff"] = emailOff },
            Notices = [new RecordNotice { Text = TranslatableText.Of(("en", "Email is off.")), When = "emailOff", Tone = "warning" }]
        };
        var on = await Render("record-view", Off("true"));
        Assert.Contains("pems-ws-notice pems-ws-notice--warning", on); Assert.Contains("Email is off.", on);
        Assert.DoesNotContain("pems-ws-notice", await Render("record-view", Off("false")));
    }

    [Fact]
    public async Task An_empty_field_may_have_its_own_text_and_a_link_to_fill_it()
    {
        // R2 of the Typed Baseline: "No preview yet. Upload a file"
        var options = new RecordViewOptions
        {
            Fields = [new RecordField { Key = "preview", Label = "Preview", Type = "image", EmptyText = TranslatableText.Of(("en", "No preview yet.")), EmptyHref = "/f/upload?id={{id}}", EmptyLabel = TranslatableText.Of(("en", "Upload a file")) }],
            Values = new Dictionary<string, string?> { ["id"] = "7", ["preview"] = "" }
        };
        var html = await Render("record-view", options);
        Assert.Contains("No preview yet.", html);
        Assert.Contains("<a href=\"/f/upload?id=7\" class=\"pems-ws-link\">Upload a file</a>", html);
        Assert.Contains("<img", await Render("record-view", options with { Values = new Dictionary<string, string?> { ["id"] = "7", ["preview"] = "/files/p.png" } }));
    }
}
