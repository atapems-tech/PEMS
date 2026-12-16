using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B12 of SCRUM-1250): the timers of a model flow: due after their hours in the status, once per repeat window, and none once the record left the status; the shape refuses
/// a timer on an unknown status, one with both notify and transition, and afterHours below 1. Pure parts; synthetic slugs only.
/// </summary>
public sealed class ModelFlowTimerTests
{
    private const string Workflow = """
        { "slug": "letter", "model": "letter",
          "statuses": [
            { "slug": "sent", "title": { "en": "Sent", "fa": "ارسال‌شده" }, "initial": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "sent" ], "to": "closed", "roles": [ "Letters.Secretary" ] } ],
          "timers": [
            { "status": "sent", "afterHours": 72, "repeatHours": 24,
              "notify": { "roles": [ "Letters.Secretary" ], "text": { "en": "The letter waits for an answer.", "fa": "نامه منتظر پاسخ است." } } } ] }
        """;

    private static readonly DateTime Entered = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    private static FlowTimer Timer => ModelFlow.Parse("mail.letter", Workflow)!.Timers.Single();
    private static IReadOnlyList<PEMS.Application.Definitions.DefinitionFieldError> Validate(string json) => SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject());

    [Fact]
    public void A_timer_is_due_after_its_hours_in_the_status()
    {
        Assert.Empty(Validate(Workflow));
        Assert.Null(ModelFlowTimers.Window(Timer, Entered, Entered.AddHours(71.9)));
        Assert.Equal(0, ModelFlowTimers.Window(Timer, Entered, Entered.AddHours(72)));
    }

    [Fact]
    public void It_repeats_once_per_repeat_window()
    {
        Assert.Equal(0, ModelFlowTimers.Window(Timer, Entered, Entered.AddHours(95)));
        Assert.Equal(1, ModelFlowTimers.Window(Timer, Entered, Entered.AddHours(96)));
        Assert.Equal(2, ModelFlowTimers.Window(Timer, Entered, Entered.AddHours(120.5)));
        var type = ModelRecords.Parse("mail", "letter", """{ "fields": [ { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }""");
        Assert.Equal(ModelFlowTimers.RelatedType(type, 0, Entered, 1), ModelFlowTimers.RelatedType(type, 0, Entered, 1));   // one notification per window
        Assert.NotEqual(ModelFlowTimers.RelatedType(type, 0, Entered, 1), ModelFlowTimers.RelatedType(type, 0, Entered.AddDays(9), 1));   // a new stay starts again
        var once = ModelFlow.Parse("mail.letter", Workflow.Replace(", \"repeatHours\": 24", "", StringComparison.Ordinal))!.Timers.Single();
        Assert.Equal(0, ModelFlowTimers.Window(once, Entered, Entered.AddHours(500)));   // without repeat: one window only
    }

    [Fact]
    public void It_stops_when_the_record_leaves_the_status()
        => Assert.Null(ModelFlowTimers.Window(Timer, null, Entered.AddHours(500)));   // no open task in the status: not in it any more

    [Fact]
    public void A_timer_on_an_unknown_status_is_refused()
        => Assert.Equal("/timers/0/status", Assert.Single(Validate(Workflow.Replace("\"status\": \"sent\"", "\"status\": \"archived\"", StringComparison.Ordinal))).Pointer);

    [Fact]
    public void A_timer_with_both_notify_and_transition_is_refused()
        => Assert.Equal("/timers/0/transition", Assert.Single(Validate(Workflow.Replace("\"repeatHours\": 24,", "\"repeatHours\": 24, \"transition\": \"close\",", StringComparison.Ordinal))).Pointer);

    [Fact]
    public void AfterHours_below_one_is_refused()
        => Assert.Equal("/timers/0/afterHours", Assert.Single(Validate(Workflow.Replace("\"afterHours\": 72", "\"afterHours\": 0", StringComparison.Ordinal))).Pointer);

    [Fact]
    public void A_transition_timer_names_a_step_leaving_its_status()
    {
        var take = Workflow.Replace("""
            "notify": { "roles": [ "Letters.Secretary" ], "text": { "en": "The letter waits for an answer.", "fa": "نامه منتظر پاسخ است." } }
            """.Trim(), "\"transition\": \"close\"", StringComparison.Ordinal);
        Assert.Empty(Validate(take));
        Assert.Equal("close", ModelFlow.Parse("mail.letter", take)!.Timers.Single().Transition);
        Assert.Equal("/timers/0/transition", Assert.Single(Validate(take.Replace("\"transition\": \"close\"", "\"transition\": \"reopen\"", StringComparison.Ordinal))).Pointer);
    }
}
