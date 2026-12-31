using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the step values.compute, and the rules of the shipped instrument definitions run through it and through the expressions: the calibration status, the next due date, the texts and
/// the priority of a work request raised from a cause and effect. No database.
/// </summary>
public sealed class AssetsInstrumentShippedTests
{
    private static JsonObject Parameters(string kind, string key) => (JsonObject)ShippedDefinitions.Payload(kind, key)["parameters"]!;

    private static JsonObject Step(string action, string name)
        => (JsonObject)Parameters("action", action)["steps"]!.AsArray().Single(s => s!["as"]?.GetValue<string>() == name)!;

    private static ActionInvocation Invocation(JsonObject parameters, params (string Name, string? Value)[] values)
        => new(values.ToDictionary(v => v.Name, v => v.Value), "en", [], "tester", parameters);

    // ---- the step values.compute

    [Fact]
    public async Task Values_compute_returns_each_named_value_as_text()
    {
        var parameters = (JsonObject)JsonNode.Parse("""{ "values": { "due": "isEmpty(values.interval) ? '' : addDays(values.date, number(values.interval))", "title": "'Check - ' + values.tag" } }""")!;
        var step = new ValuesComputeStep();

        Assert.Empty(step.ValidateParameters(parameters));
        Assert.Equal(new[] { "due", "title" }, step.ReturnedKeys(parameters));
        var outcome = await step.ExecuteAsync(Invocation(parameters, ("interval", "30"), ("date", "2026-01-10"), ("tag", "PT-101")), default);
        Assert.True(outcome.Ok);
        Assert.StartsWith("2026-02-09", outcome.Returned!["due"]);
        Assert.Equal("Check - PT-101", outcome.Returned["title"]);

        var empty = await step.ExecuteAsync(Invocation(parameters, ("interval", null), ("date", "2026-01-10"), ("tag", "PT-101")), default);
        Assert.Equal("", empty.Returned!["due"]);
    }

    [Fact]
    public async Task Values_compute_refuses_with_the_message_of_the_first_rule_that_holds()
    {
        var parameters = (JsonObject)JsonNode.Parse("""{ "refuse": [ { "when": "isEmpty(values.actor)", "message": { "en": "No actor.", "fa": "بدون کاربر." } } ], "values": { "a": "1 + 1" } }""")!;
        var step = new ValuesComputeStep();

        Assert.Empty(step.ValidateParameters(parameters));
        var refused = await step.ExecuteAsync(Invocation(parameters, ("actor", "")), default);
        Assert.False(refused.Ok);
        Assert.Equal("No actor.", refused.FormError!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.True((await step.ExecuteAsync(Invocation(parameters, ("actor", "7")), default)).Ok);
    }

    [Fact]
    public void Values_compute_refuses_wrong_parameters_at_the_check()
    {
        var step = new ValuesComputeStep();

        Assert.Contains(step.ValidateParameters(new JsonObject()), e => e.Pointer == "/values");
        Assert.Contains(step.ValidateParameters((JsonObject)JsonNode.Parse("""{ "values": { "a": "row.x" } }""")!), e => e.Pointer == "/values/a");
        Assert.Contains(step.ValidateParameters((JsonObject)JsonNode.Parse("""{ "values": { "a": "1" }, "other": 1 }""")!), e => e.Pointer == "/other");
        Assert.Contains(step.ValidateParameters((JsonObject)JsonNode.Parse("""{ "values": { "a": "1" }, "refuse": [ { "when": "values.x == 1" } ] }""")!), e => e.Pointer == "/refuse/0/message");
    }

    // ---- the shipped instrument definitions

    [Fact]
    public void A_calibration_work_order_keeps_who_made_it_for_the_duty_rules()
    {
        var steps = ShippedDefinitions.Payload("action", "instrument-generate-calibration-work-order")["parameters"]!["steps"]!.AsArray();
        Assert.Equal(("record.create", "work.work-order"), ((string)steps[^2]!["handler"]!, (string)steps[^2]!["parameters"]!["model"]!));
        Assert.Equal("access.record", (string)steps[^1]!["handler"]!);
    }

    [Theory]
    [InlineData("instrument-grid", null, "Unknown")]
    [InlineData("instrument-grid", -1, "Overdue")]
    [InlineData("instrument-grid", 0, "DueSoon")]
    [InlineData("instrument-grid", 30, "DueSoon")]
    [InlineData("instrument-grid", 31, "OK")]
    [InlineData("instrument-head", -1, "Overdue")]
    [InlineData("instrument-head", 31, "OK")]
    public void The_calibration_status_is_overdue_due_within_thirty_days_ok_or_unknown(string source, int? days, string expected)
    {
        var today = new DateTime(2026, 6, 15);
        var expression = Parameters("data-source", source)["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "calibrationStatus")!["expression"]!.GetValue<string>();
        var row = new Dictionary<string, object?> { ["next-calibration-due"] = days is int d ? today.AddDays(d).ToString("yyyy-MM-dd") : null };

        Assert.Equal(expected, ExpressionCompiler.Compile(expression, new[] { "row" }).Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, today)));
    }

    [Fact]
    public void The_range_and_the_setpoints_of_the_head_are_empty_without_both_values()
    {
        string Computed(string name) => Parameters("data-source", "instrument-head")["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == name)!["expression"]!.GetValue<string>();
        object? Run(string name, Dictionary<string, object?> row) => ExpressionCompiler.Compile(Computed(name), new[] { "row" }).Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, DateTime.Today));

        Assert.Equal("", Run("range", new() { ["range-min"] = null, ["range-max"] = null }));
        Assert.Equal("0 - 100", Run("range", new() { ["range-min"] = 0d, ["range-max"] = 100d }));
        Assert.Equal("", Run("setpoints", new() { ["alarm-setpoint"] = null, ["trip-setpoint"] = null }));
        Assert.Equal("80 / 95", Run("setpoints", new() { ["alarm-setpoint"] = 80d, ["trip-setpoint"] = 95d }));
    }

    [Theory]
    [InlineData("90", "2026-04-10")]
    [InlineData("", "")]
    public async Task The_next_calibration_is_due_after_the_interval_of_the_instrument_and_never_without_one(string interval, string expected)
    {
        var due = (JsonObject)Step("instrument-add-calibration", "due")["parameters"]!;

        var next = (await new ValuesComputeStep().ExecuteAsync(Invocation(due, ("calibrationDate", "2026-01-10"), ("interval", interval)), default)).Returned!["nextDue"]!;

        Assert.Equal(expected, next.Length > 10 ? next[..10] : next);
    }

    [Theory]
    [InlineData("Critical", "Urgent")]   // the highest priority a work request has
    [InlineData("High", "High")]
    [InlineData("Low", "High")]
    [InlineData("", "High")]
    public async Task A_work_request_raised_from_a_cause_and_effect_takes_its_texts_and_priority_from_the_alarm(string alarmPriority, string expected)
    {
        var text = (JsonObject)Step("instrument-raise-work-request", "text")["parameters"]!;
        var step = new ValuesComputeStep();

        var outcome = await step.ExecuteAsync(Invocation(text, ("employee", "5"), ("alarmTag", "PAH-101"), ("alarmType", "High"), ("alarmPriority", alarmPriority), ("cause", "c"), ("effect", "e"),
            ("actionType", "Trip"), ("tripSignal", ""), ("equipment", "12"), ("equipmentTag", "P-101")), default);

        Assert.True(outcome.Ok);
        Assert.Equal("I&C Alarm/Trip - PAH-101 - Equipment P-101", outcome.Returned!["title"]);
        Assert.Equal("Alarm PAH-101 (High): cause «c» → effect «e» - action: Trip.", outcome.Returned["condition"]);
        Assert.Equal(expected, outcome.Returned["priority"]);

        // a user without an employee is refused before anything is written
        Assert.False((await step.ExecuteAsync(Invocation(text, ("employee", null), ("alarmTag", "PAH-101")), default)).Ok);
    }

    [Theory]
    [InlineData("en", "Inspection Alert - Vibration - Equipment P-101", "Inspection Vibration on 2026-01-10: measured 12.5 mm/s, outside the limits  to 10 mm/s.")]
    [InlineData("fa", "هشدار بازرسی - Vibration - تجهیز P-101", "بازرسی Vibration در تاریخ 2026-01-10: مقدار 12.5 mm/s، بیرون از حدود  تا 10 mm/s.")]
    public async Task A_work_request_raised_from_an_inspection_speaks_the_language_of_the_user(string culture, string title, string finding)
    {
        var action = (JsonObject)ParameterSettings.WithOwnTexts(ShippedDefinitions.Load("action", "inspection-raise-work-request")["payload"], culture)!;
        var text = (JsonObject)action["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == "text")!["parameters"]!;

        var outcome = await new ValuesComputeStep().ExecuteAsync(Invocation(text, ("type", "Vibration"), ("date", "2026-01-10T08:30:00"), ("value", "12.5000"), ("unit", "mm/s"),
            ("lower", null), ("upper", "10.0000"), ("equipment", "12"), ("equipmentTag", "P-101")), default);

        Assert.True(outcome.Ok);
        Assert.Equal((title, finding), (outcome.Returned!["title"], outcome.Returned["finding"]));
    }
}
