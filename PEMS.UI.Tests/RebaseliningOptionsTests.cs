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

    [Fact]
    public async Task A_stepper_stage_shows_its_detail_under_the_label_and_a_mark_by_state()
    {
        var o = new StepperOptions
        {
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
}
