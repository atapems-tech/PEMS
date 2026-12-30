using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the maintenance plan of the shipped model <c>work.pm-plan</c>: the rules of its create, the values its form starts with, the overdue rule and the meter reading. The steps that work
/// out values run as the engine runs them; no database.
/// </summary>
public sealed class PmPlanShippedTests
{
    private static JsonArray CreateSteps() => (JsonArray)ShippedDefinitions.Payload("action", "maintenance-plan-create")["parameters"]!["steps"]!;
    private static JsonArray FormSteps() => (JsonArray)ShippedDefinitions.Payload("data-source", "maintenance-plan-form")["parameters"]!["steps"]!;
    private static JsonObject Step(JsonArray steps, string name) => steps.OfType<JsonObject>().Single(s => (string?)s["as"] == name);

    /// <summary>Runs one values.compute step of the shipped steps with the values the step is given.</summary>
    private static ActionOutcome Run(JsonArray steps, string name, Dictionary<string, string?> values)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", [], "tester", (JsonObject)Step(steps, name)["parameters"]!.DeepClone()), default).GetAwaiter().GetResult();

    private static string? Refusal(ActionOutcome outcome) => outcome.Ok ? null : outcome.FormError!.Texts["en"];

    private static Dictionary<string, string?> With(Dictionary<string, string?> values, params (string Name, string? Value)[] changes)
    {
        var copy = new Dictionary<string, string?>(values, StringComparer.Ordinal);
        foreach (var (name, value) in changes) copy[name] = value;
        return copy;
    }

    // the values of a valid calendar plan, as the steps r (the first rules) and n (the rest, and the values written) get them
    private static Dictionary<string, string?> Rules() => new(StringComparer.Ordinal)
    {
        ["type"] = "Preventive", ["status"] = "Active", ["aactive"] = "true", ["astatus"] = "Active", ["title"] = "Quarterly lubrication", ["trigger"] = "Calendar",
        ["interval"] = "30", ["due"] = DateTime.Today.AddDays(10).ToString("yyyy-MM-dd"), ["allowpast"] = "false"
    };

    private static Dictionary<string, string?> Rest() => new(StringComparer.Ordinal)
    {
        ["type"] = "Preventive", ["inspection"] = null, ["trigger"] = "Calendar", ["interval"] = "30", ["due"] = DateTime.Today.AddDays(10).ToString("yyyy-MM-dd"),
        ["metertype"] = "", ["meterinterval"] = "", ["mode"] = "", ["jobplan"] = "1"
    };

    /// <summary>The assignment and its strategy are read under the right of the page, not under MaintenanceStrategy.View; a missing one is told in both languages.</summary>
    [Fact]
    public void The_create_and_its_form_read_the_assignment_and_the_strategy_under_the_right_to_create()
    {
        foreach (var steps in new[] { CreateSteps(), FormSteps() })
            foreach (var (name, recordModel) in new[] { ("a", "maintenance.strategy-assignment"), ("s", "maintenance.strategy") })
            {
                var read = Step(steps, name);
                Assert.Equal(("record.read", recordModel, "MaintenancePlan.Create"), ((string?)read["handler"], (string?)read["parameters"]!["model"], (string?)read["parameters"]!["permission"]));
                Assert.NotNull(read["parameters"]!["missing"]!["fa"]);
            }
    }

    [Fact]
    public void A_plan_is_numbered_per_tag_takes_an_active_job_plan_and_asks_the_right_to_create_and_to_edit()
    {
        var model = ShippedDefinitions.Payload("model", "work.pm-plan");
        var fields = model["fields"]!.AsArray().OfType<JsonObject>().ToDictionary(f => (string)f["slug"]!);

        Assert.Equal("PM-{field:equipment.tag-number}-{counter:MaintenancePlan:{field:equipment.tag-number}:3}", (string?)fields["plan-number"]["numbering"]);
        Assert.True((bool)fields["job-plan"]["mustExist"]!["where"]!["is-active"]!);
        Assert.Equal(("MaintenancePlan.Create", "MaintenancePlan.Edit"), ((string?)model["gates"]!["create"]!["permission"], (string?)model["gates"]!["edit"]!["permission"]));
    }

    [Theory]
    [InlineData("", "Preventive", "Meter", "Meter")]        // nothing posted: the trigger the strategy recommends
    [InlineData(null, "CBM", "Meter", "Calendar")]          // a condition based strategy is inspected by the calendar
    [InlineData("", "Predictive", "Both", "Calendar")]
    [InlineData(" Both ", "Preventive", "Calendar", "Both")] // the posted one, trimmed
    public void The_trigger_is_the_posted_one_else_the_one_of_the_strategy(string? posted, string type, string recommended, string expected)
    {
        var outcome = Run(CreateSteps(), "t", new() { ["posted"] = posted, ["type"] = type, ["recommended"] = recommended, ["active"] = "true", ["status"] = "Active" });
        Assert.Equal(expected, outcome.Returned!["trigger"]);
        Assert.Equal("Active", outcome.Returned["status"]);
        // a strategy that is not active counts as retired
        Assert.Equal("Retired", Run(CreateSteps(), "t", new() { ["posted"] = posted, ["type"] = type, ["recommended"] = recommended, ["active"] = "false", ["status"] = "Active" }).Returned!["status"]);
    }

    [Fact]
    public void A_valid_calendar_plan_passes_and_its_title_is_trimmed()
    {
        var outcome = Run(CreateSteps(), "r", With(Rules(), ("title", "  Quarterly lubrication ")));
        Assert.True(outcome.Ok);
        Assert.Equal("Quarterly lubrication", outcome.Returned!["title"]);
        Assert.True(Run(CreateSteps(), "n", Rest()).Ok);
    }

    [Theory]
    [InlineData("type", "Nonsense", "The strategy type is not valid.")]
    [InlineData("type", "RunToFailure", "A maintenance plan cannot be created for a RunToFailure strategy: it has no scheduled task.")]
    [InlineData("type", "Corrective", "A maintenance plan cannot be created for a Corrective strategy: it has no scheduled task.")]
    [InlineData("type", "Redesign", "A maintenance plan cannot be created for a Redesign strategy: it has no scheduled task.")]
    [InlineData("status", "Draft", "Only an approved or active strategy can be used.")]
    [InlineData("status", "Retired", "Only an approved or active strategy can be used.")]
    [InlineData("status", "Superseded", "Only an approved or active strategy can be used.")]
    [InlineData("aactive", "false", "The assignment is not active.")]
    [InlineData("astatus", "Retired", "The assignment is not active.")]
    [InlineData("title", "fvv", "The plan title must be at least 5 characters and contain letters.")]
    [InlineData("title", "12345 678", "The plan title must be at least 5 characters and contain letters.")]
    [InlineData("title", null, "The plan title must be at least 5 characters and contain letters.")]
    [InlineData("interval", "0", "The interval must be greater than zero.")]
    [InlineData("interval", "-2", "The interval must be greater than zero.")]
    [InlineData("interval", "", "The interval must be greater than zero.")]
    [InlineData("due", "2020-01-01", "The next due date is in the past. Confirm explicitly to allow it.")]
    public void The_first_rules_refuse_with_their_own_text(string name, string? value, string expected)
        => Assert.Equal(expected, Refusal(Run(CreateSteps(), "r", With(Rules(), (name, value)))));

    [Fact]
    public void The_interval_is_asked_before_the_due_date_a_persian_title_counts_and_a_past_due_date_passes_when_confirmed()
    {
        // a negative interval and a due date of 2020: the interval rule answers first
        Assert.Equal("The interval must be greater than zero.", Refusal(Run(CreateSteps(), "r", With(Rules(), ("interval", "-2"), ("due", "2020-01-01")))));
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("due", "2020-01-01"), ("allowpast", "true"))).Ok);
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("title", "روغن‌کاری ماهانه"))).Ok);
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("status", "Approved"))).Ok);   // approved but not yet active is allowed
        // a meter plan has no calendar rules
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("trigger", "Meter"), ("interval", ""), ("due", "2020-01-01"))).Ok);
    }

    [Fact]
    public void The_meter_the_condition_based_the_schedule_and_the_job_plan_rules_refuse_with_their_own_text()
    {
        var meter = With(Rest(), ("trigger", "Meter"), ("interval", ""), ("due", ""));
        Assert.Equal("The meter type is required for a meter-based trigger.", Refusal(Run(CreateSteps(), "n", meter)));
        Assert.Equal("The meter type is required for a meter-based trigger.", Refusal(Run(CreateSteps(), "n", With(meter, ("metertype", "Litres"), ("meterinterval", "10")))));
        Assert.Equal("The meter interval must be greater than zero.", Refusal(Run(CreateSteps(), "n", With(meter, ("metertype", "RunningHours"), ("meterinterval", "0")))));
        Assert.True(Run(CreateSteps(), "n", With(meter, ("metertype", "RunningHours"), ("meterinterval", "2000"))).Ok);

        const string calendarOnly = "Condition-based strategies use a calendar inspection interval only; a meter trigger is not allowed.";
        foreach (var type in new[] { "CBM", "Predictive" })
        {
            Assert.Equal(calendarOnly, Refusal(Run(CreateSteps(), "n", With(meter, ("type", type), ("metertype", "RunningHours"), ("meterinterval", "100")))));
            Assert.Equal(calendarOnly, Refusal(Run(CreateSteps(), "n", With(Rest(), ("type", type), ("trigger", "Both"), ("metertype", "RunningHours"), ("meterinterval", "100")))));
            Assert.True(Run(CreateSteps(), "n", With(Rest(), ("type", type))).Ok);
        }
        Assert.Equal("The plan interval cannot exceed the strategy inspection interval (30 days).", Refusal(Run(CreateSteps(), "n", With(Rest(), ("type", "CBM"), ("interval", "60"), ("inspection", "30")))));
        Assert.True(Run(CreateSteps(), "n", With(Rest(), ("type", "CBM"), ("interval", "30"), ("inspection", "30"))).Ok);
        Assert.True(Run(CreateSteps(), "n", With(Rest(), ("interval", "60"), ("inspection", "30"))).Ok);   // only a condition based strategy is held to its inspection interval

        Assert.Equal("A job plan is required for this strategy type.", Refusal(Run(CreateSteps(), "n", With(Rest(), ("jobplan", "")))));
    }

    [Fact]
    public void The_values_written_keep_only_what_the_trigger_uses_and_the_due_date_defaults_to_today_plus_the_interval()
    {
        // hidden form fields are still posted: a calendar plan carries no meter values, a meter plan no calendar values
        var calendar = Run(CreateSteps(), "n", With(Rest(), ("metertype", "Cycles"), ("meterinterval", "500"), ("mode", "Floating"))).Returned!;
        Assert.Equal(("30", "", "", "Floating"), (calendar["interval"], calendar["metertype"], calendar["meterinterval"], calendar["mode"]));
        Assert.Equal(DateTime.Today.AddDays(10).ToString("yyyy-MM-dd"), calendar["due"]);

        var meter = Run(CreateSteps(), "n", With(Rest(), ("trigger", "Meter"), ("metertype", "RunningHours"), ("meterinterval", "2000"))).Returned!;
        Assert.Equal(("", "", "RunningHours", "2000", "Fixed"), (meter["interval"], meter["due"], meter["metertype"], meter["meterinterval"], meter["mode"]));

        var both = Run(CreateSteps(), "n", With(Rest(), ("trigger", "Both"), ("metertype", "Cycles"), ("meterinterval", "500"))).Returned!;
        Assert.Equal(("30", "Cycles", "500"), (both["interval"], both["metertype"], both["meterinterval"]));

        // no due date: now plus the interval (the time of day is kept)
        var before = DateTime.Now.AddDays(30).AddSeconds(-2);
        var due = DateTime.Parse(Run(CreateSteps(), "n", With(Rest(), ("due", ""))).Returned!["due"]!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(due, before, DateTime.Now.AddDays(30).AddSeconds(2));
    }

    // ---------- the values the form starts with ----------

    private static string? Suggested(string type, string? defaultInterval, string? inspection, string? criticality, string overrideStatus = "None", string? overrideInterval = null)
    {
        var b = Run(FormSteps(), "b", new() { ["type"] = type, ["ostatus"] = overrideStatus, ["ointerval"] = overrideInterval, ["inspection"] = inspection, ["defaultinterval"] = defaultInterval, ["cls"] = criticality }).Returned!;
        var x = Run(FormSteps(), "x", new() { ["base"] = b["base"], ["factor"] = b["factor"] }).Returned!;
        return Run(FormSteps(), "i", new() { ["base"] = b["base"], ["approved"] = b["approved"], ["x"] = x["x"] }).Returned!["days"];
    }

    [Theory]
    [InlineData(90, "A", "45")]
    [InlineData(90, "B", "90")]
    [InlineData(90, "C", "135")]
    [InlineData(90, null, "90")]      // not rated
    [InlineData(30, "A", "15")]
    [InlineData(1, "A", "1")]         // never under one day
    [InlineData(5, "A", "2")]         // 2.5 rounds to the even day
    [InlineData(7, "A", "4")]         // 3.5 too
    [InlineData(3, "C", "4")]         // 4.5
    [InlineData(5, "C", "8")]         // 7.5
    public void The_suggested_interval_scales_with_the_criticality(int days, string? criticality, string expected)
        => Assert.Equal(expected, Suggested("Preventive", days.ToString(), null, criticality));

    [Fact]
    public void The_suggested_interval_is_the_inspection_interval_of_a_condition_based_strategy_and_exactly_the_approved_override()
    {
        Assert.Equal("14", Suggested("CBM", "90", "14", null));
        Assert.Equal("90", Suggested("CBM", "90", null, null));           // no inspection interval: the default one
        Assert.Equal("90", Suggested("Preventive", "90", "14", null));    // not condition based
        Assert.Equal("", Suggested("Preventive", null, null, "A"));       // nothing to suggest
        Assert.Equal("30", Suggested("Preventive", "30", null, null, "Pending", "14"));    // before the approval the override is not used
        Assert.Equal("30", Suggested("Preventive", "30", null, null, "Rejected", "14"));
        Assert.Equal("14", Suggested("Preventive", "30", null, null, "Approved", "14"));
        Assert.Equal("14", Suggested("Preventive", "30", null, "A", "Approved", "14"));    // the approved value as it is: the criticality scales only the default
    }

    [Fact]
    public void The_form_starts_with_the_identity_the_suggested_title_and_the_trigger_of_the_strategy()
    {
        var values = new Dictionary<string, string?>
        {
            ["tag"] = "80-P-101", ["sid"] = "12", ["ver"] = "3", ["type"] = "CBM", ["recommended"] = "Meter", ["fmname"] = "Seal leakage", ["fmfa"] = "نشتی", ["days"] = "15", ["cls"] = "A"
        };
        var v = Run(FormSteps(), "v", values).Returned!;
        Assert.Equal("#12 v3 CBM", v["strategy"]);
        Assert.Equal("Seal leakage", v["failureMode"]);
        Assert.Equal("80-P-101 - Seal leakage - CBM", v["title"]);
        Assert.Equal("Calendar", v["triggerType"]);
        Assert.Equal("15 (A)", v["suggestedInterval"]);

        var bare = Run(FormSteps(), "v", With(values, ("type", "Preventive"), ("fmname", null), ("days", ""), ("cls", "Unrated"))).Returned!;
        Assert.Equal(("نشتی", "80-P-101 - Preventive", "Meter", ""), (bare["failureMode"], bare["title"], bare["triggerType"], bare["suggestedInterval"]));
        Assert.Equal("", Run(FormSteps(), "v", With(values, ("fmname", null), ("fmfa", null))).Returned!["failureMode"]);
        Assert.Equal("Unrated", Run(FormSteps(), "b", new() { ["type"] = "Preventive", ["ostatus"] = "None", ["defaultinterval"] = "30" }).Returned!["cls"]);
    }

    /// <summary>A planner without MaintenanceStrategy.View, Equipment.View or the master data right sees every label of the choices.</summary>
    [Fact]
    public void The_labels_of_the_assignment_choices_are_read_under_the_right_of_the_page_and_a_failure_mode_shows_a_name()
    {
        var list = (JsonObject)ShippedDefinitions.Payload("data-source", "maintenance-plan-assignments")["parameters"]!;
        Assert.Equal("MaintenancePlan.Create", (string?)list["permission"]);
        Assert.All(list["lookups"]!.AsArray().OfType<JsonObject>(), l => Assert.True(RecordLookups.UnderGrid(l)));

        // the failure mode shows its name, else its Persian name
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["failureModeName"] = "Seal leakage", ["failureModeNameFa"] = "نشتی" }, new() { ["failureModeName"] = "", ["failureModeNameFa"] = "نشتی" }, new() { ["failureModeName"] = null, ["failureModeNameFa"] = null }
        };
        RecordReadColumns.FillComputed(rows, (JsonArray)list["computed"]!, new Dictionary<string, object?>(), [], DateTime.Now);
        Assert.Equal(new object?[] { "Seal leakage", "نشتی" }, rows.Take(2).Select(r => r["failureMode"]));
        Assert.True(string.IsNullOrEmpty((string?)rows[2]["failureMode"]));
    }

    /// <summary>The stored tables of the two models, their one reader right, and no row added or removed through the model.</summary>
    [Theory]
    [InlineData("strategy", "MaintenanceStrategy", "MaintenanceStrategies", "MaintenanceStrategy.View")]
    [InlineData("strategy-assignment", "MaintenanceStrategyAssignment", "MaintenanceStrategyAssignments", "MaintenanceStrategy.View")]   // the plan form reads both under its own right (record.read permission, allRows of the choices)
    public void The_strategy_tables_keep_their_names_and_open_no_row_without_the_right(string slug, string entity, string table, string permission)
    {
        var type = ModelRecords.Parse("maintenance", slug, ShippedDefinitions.Payload("model", "maintenance." + slug));
        var adopt = (JsonObject)ShippedDefinitions.Payload("model", "maintenance." + slug)["adopt"]!;
        Assert.Equal((table, entity + "Id"), ((string?)adopt["table"]!["name"], (string?)adopt["table"]!["key"]));
        Assert.True((bool)adopt["write"]!);
        Assert.Subset(ModelDerivedOff.Of(ShippedDefinitions.Payload("model", "maintenance." + slug).AsObject()).ToHashSet(), new HashSet<string> { "create", "edit", "delete" });
        Assert.False(type.RowAccessDefaultAll);   // no row for a reader without the right
        Assert.Equal(permission.Split(','), type.RowAccess!.Where(r => r.Permission is not null).Select(r => r.Permission!));
        Assert.DoesNotContain(type.RowAccess!, r => r.Everyone);
    }

    // ---------- the list and the meter reading ----------

    private static bool? Overdue(Dictionary<string, object?> row)
    {
        var rows = new List<Dictionary<string, object?>> { row };
        RecordReadColumns.FillComputed(rows, (JsonArray)ShippedDefinitions.Payload("data-source", "maintenance-plan-list")["parameters"]!["computed"]!.DeepClone(), new Dictionary<string, object?>(), [], new DateTime(2026, 12, 22, 12, 0, 0));
        return rows[0]["isOverdue"] as bool?;
    }

    [Fact]
    public void A_plan_is_overdue_when_its_due_date_has_passed_or_its_meter_reached_the_next_due()
    {
        Assert.True(Overdue(new() { ["next-due-date"] = "2026-12-21T00:00:00", ["next-due-meter-reading"] = null, ["last-execution-meter-reading"] = null }));
        Assert.False(Overdue(new() { ["next-due-date"] = "2027-01-05T00:00:00", ["next-due-meter-reading"] = null, ["last-execution-meter-reading"] = null }));
        Assert.True(Overdue(new() { ["next-due-date"] = null, ["next-due-meter-reading"] = 2000m, ["last-execution-meter-reading"] = 2000m }));
        Assert.False(Overdue(new() { ["next-due-date"] = null, ["next-due-meter-reading"] = 2000m, ["last-execution-meter-reading"] = 1500m }));
        Assert.False(Overdue(new() { ["next-due-date"] = null, ["next-due-meter-reading"] = null, ["last-execution-meter-reading"] = null }));
    }

    /// <summary>A reader of the plans needs no MaintenanceStrategy.View to see the type of the strategy.</summary>
    [Fact]
    public void The_strategy_type_of_the_list_is_read_under_the_right_of_the_list()
        => Assert.Equal("grid", (string?)ShippedDefinitions.Payload("data-source", "maintenance-plan-list")["parameters"]!["lookups"]!.AsArray().Single(l => (string?)l!["name"] == "strategyType")!["labelAccess"]);

    [Fact]
    public void The_reading_becomes_the_last_reading_and_the_next_due_is_the_reading_plus_the_interval()
    {
        var set = (JsonObject)Step((JsonArray)ShippedDefinitions.Payload("action", "maintenance-plan-record-meter")["parameters"]!["steps"]!, "meter")["parameters"]!["set"]!;
        var values = new Dictionary<string, string?> { ["planId"] = "5", ["currentReading"] = "1250.5" };
        var row = new Dictionary<string, object?> { ["trigger-type"] = "Meter", ["meter-interval"] = 2000m, ["last-execution-meter-reading"] = 1000m, ["next-due-meter-reading"] = 3000m };

        var (changes, problem) = RecordUpdateWhereAction.Changes(ModelRecords.Parse("work", "pm-plan", ShippedDefinitions.Payload("model", "work.pm-plan")), set, values, row, "planner");

        Assert.Null(problem);
        Assert.Equal(1250.5m, Convert.ToDecimal(changes!["last-execution-meter-reading"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(3250.5m, Convert.ToDecimal(changes["next-due-meter-reading"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(2, changes.Count);
    }
}
