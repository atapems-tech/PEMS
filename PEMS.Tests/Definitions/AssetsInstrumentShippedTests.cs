using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, assets): light spec tests of the step values.compute and of the shipped definitions that replace the instrument service and the instrument passport operations:
/// the models parse, their sources and actions pass the check of their engine part, and the rules the C# held (the calibration status, the next due date, the texts and the priority of a
/// work request raised from a cause and effect, one active control loop) are data. No database.
/// </summary>
public sealed class AssetsInstrumentShippedTests
{
    private static readonly string[] Models = ["instrument", "calibration", "alarm", "cause-effect", "control-loop"];

    private static JsonObject Model(string slug) => ShippedDefinitions.Payload("model", "assets." + slug);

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
    public void The_models_parse_and_the_module_lists_them()
    {
        var listed = JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", "assets.json")))!["payload"]!["contents"]!["models"]!.AsArray().Select(m => m!.GetValue<string>()).ToArray();

        foreach (var slug in Models)
        {
            Assert.NotEmpty(ModelRecords.Parse("assets", slug, Model(slug).ToJsonString()).Fields);
            Assert.Contains("assets." + slug, listed);
        }
    }

    [Fact]
    public void The_instrument_service_and_the_converted_operations_are_gone()
    {
        var web = typeof(EngineRegistrations).Assembly;
        var application = typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly;

        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.InstrumentService"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.IInstrumentService"));
        Assert.Null(application.GetType("PEMS.Application.DTOs.InstrumentListDto"));
        // the calibration work order is steps that end in a record of the work order model
        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.InstrumentFunctions"));
        var steps = ShippedDefinitions.Payload("action", "instrument-generate-calibration-work-order")["parameters"]!["steps"]!.AsArray();
        Assert.Equal(("record.create", "work.work-order"), ((string)steps[^1]!["handler"]!, (string)steps[^1]!["parameters"]!["recordType"]!));
    }

    [Theory]
    [InlineData("instrument-grid")]
    [InlineData("instrument-head")]
    [InlineData("instrument-calibrations")]
    [InlineData("instrument-cause-effects")]
    public void The_record_sources_pass_the_check_of_the_record_grid(string key)
    {
        var payload = ShippedDefinitions.Payload("data-source", key);

        Assert.Equal("record", payload["provider"]!.GetValue<string>());
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters((JsonObject)payload["parameters"]!));
    }

    [Fact]
    public void The_counts_of_the_instrument_list_are_one_aggregate_by_calibration_status()
    {
        var payload = ShippedDefinitions.Payload("data-source", "instrument-counts");
        var parameters = (JsonObject)payload["parameters"]!;

        Assert.Equal("record-aggregate", payload["provider"]!.GetValue<string>());
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(parameters));
        Assert.Equal(new[] { "total", "overdue", "dueSoon", "unknown", "ok" }, parameters["measures"]!.AsArray().Select(m => m!["name"]!.GetValue<string>()).ToArray());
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

    [Fact]
    public async Task A_calibration_writes_its_row_and_the_two_dates_of_the_instrument_in_one_action()
    {
        var payload = ShippedDefinitions.Payload("action", "instrument-add-calibration");
        var steps = payload["parameters"]!["steps"]!.AsArray();

        Assert.Equal("action.steps", payload["handler"]!.GetValue<string>());
        Assert.Equal(new[] { "record.read", "values.compute", "record.create", "record.update" }, steps.Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        Assert.Equal("assets.calibration", steps[2]!["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("Routine", steps[2]!["parameters"]!["defaults"]!["calibration-type"]!.GetValue<string>());
        Assert.Equal("Pass", steps[2]!["parameters"]!["defaults"]!["result"]!.GetValue<string>());
        Assert.Equal("step:due.nextDue", steps[3]!["values"]!["nextCalibrationDue"]!.GetValue<string>());

        // the next due date is the calibration date plus the interval of the instrument; none without an interval
        var due = (JsonObject)Step("instrument-add-calibration", "due")["parameters"]!;
        var step = new ValuesComputeStep();
        Assert.Empty(step.ValidateParameters(due));
        Assert.StartsWith("2026-04-10", (await step.ExecuteAsync(Invocation(due, ("calibrationDate", "2026-01-10"), ("interval", "90")), default)).Returned!["nextDue"]);
        Assert.Equal("", (await step.ExecuteAsync(Invocation(due, ("calibrationDate", "2026-01-10"), ("interval", "")), default)).Returned!["nextDue"]);
    }

    [Theory]
    [InlineData("Critical", "Critical")]
    [InlineData("High", "High")]
    [InlineData("Low", "High")]
    [InlineData("", "High")]
    public async Task A_work_request_raised_from_a_cause_and_effect_takes_its_texts_and_priority_from_the_alarm(string alarmPriority, string expected)
    {
        var text = (JsonObject)Step("instrument-raise-work-request", "text")["parameters"]!;
        var step = new ValuesComputeStep();
        Assert.Empty(step.ValidateParameters(text));

        var outcome = await step.ExecuteAsync(Invocation(text, ("employee", "5"), ("alarmTag", "PAH-101"), ("alarmType", "High"), ("alarmPriority", alarmPriority), ("cause", "c"), ("effect", "e"),
            ("actionType", "Trip"), ("tripSignal", ""), ("equipment", "12")), default);

        Assert.True(outcome.Ok);
        Assert.Equal("I&C Alarm/Trip - PAH-101 - Equipment #12", outcome.Returned!["title"]);
        Assert.Equal("Alarm PAH-101 (High): cause «c» → effect «e» - action: Trip.", outcome.Returned["condition"]);
        Assert.Equal(expected, outcome.Returned["priority"]);

        // a user without an employee is refused before anything is written
        Assert.False((await step.ExecuteAsync(Invocation(text, ("employee", null), ("alarmTag", "PAH-101")), default)).Ok);
        var create = Step("instrument-raise-work-request", "request");
        Assert.Equal("work.work-request", create["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("context:employeeId", create["values"]!["requestedBy"]!.GetValue<string>());
    }

    [Fact]
    public void An_instrument_has_at_most_one_active_control_loop()
    {
        var rule = Model("control-loop")["rules"]![0]!;

        Assert.Equal("create", rule["on"]!.GetValue<string>());
        Assert.Equal("counts.active > 0", rule["when"]!.GetValue<string>());
        Assert.Equal("assets.control-loop", rule["counts"]!["active"]!["recordType"]!.GetValue<string>());
        Assert.True(rule["counts"]!["active"]!["where"]!["is-active"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("instrument-add-alarm", "assets.alarm")]
    [InlineData("instrument-add-cause-effect", "assets.cause-effect")]
    [InlineData("instrument-assign-control-loop", "assets.control-loop")]
    public void The_child_rows_of_an_instrument_are_record_creates(string action, string model)
    {
        var payload = ShippedDefinitions.Payload("action", action);

        Assert.Equal("record.create", payload["handler"]!.GetValue<string>());
        Assert.Equal(model, payload["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Empty(new RecordCreateAction(null!).ValidateParameters((JsonObject)payload["parameters"]!));
        Assert.True(ShippedDefinitions.Exists("form", action), action);
    }

    [Fact]
    public void The_screens_keep_no_source_or_action_of_the_deleted_operations()
    {
        foreach (var screen in new[] { "instruments", "instrument-passport" })
        {
            var text = ShippedDefinitions.Load("page", screen).ToJsonString();
            foreach (var operation in new[] { "List", "Counts", "Head", "Calibrations", "CauseEffects", "AddCalibration", "AddAlarm", "AddCauseEffect", "AssignControlLoop", "RaiseWorkRequest" })
                Assert.DoesNotContain("\"model\":\"Instrument\",\"action\":\"" + operation + "\"", text);
        }
    }
}
