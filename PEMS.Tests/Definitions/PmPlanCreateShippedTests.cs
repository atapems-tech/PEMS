using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the plan create page is definitions: the assignment choices are a record grid over the read-only model <c>maintenance.strategy-assignment</c>, the values the form starts with are the steps-row source
/// <c>maintenance-plan-form</c> and the create is the steps action <c>maintenance-plan-create</c> of the SHIPPED model <c>work.pm-plan</c>. MaintenancePlanCommandService, PlanRules and the
/// operations MaintenancePlanPage.AssignmentChoices, FormOf and Create are deleted. Spec tests on the shipped definitions for what that code did (the cases of the deleted
/// RcmRulesTests plan rules and RcmPlanAndSchedulingTests D15 to D18). Pure: no database; the steps that work out values run as the engine runs them.
/// </summary>
public sealed class PmPlanCreateShippedTests
{
    private static JsonArray CreateSteps() => (JsonArray)ShippedDefinitions.Payload("action", "maintenance-plan-create")["parameters"]!["steps"]!;
    private static JsonArray FormSteps() => (JsonArray)ShippedDefinitions.Payload("data-source", "maintenance-plan-form")["parameters"]!["steps"]!;
    private static JsonObject Step(JsonArray steps, string name) => steps.OfType<JsonObject>().Single(s => (string?)s["as"] == name);

    private static IServiceProvider Handlers()
    {
        var services = new ServiceCollection();
        foreach (var h in ShippedKinds.ActionHandlers()) services.AddSingleton(typeof(IActionHandler), h);
        return services.BuildServiceProvider();
    }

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

    [Fact]
    public void The_parts_are_shipped_valid_and_under_the_right_the_old_operations_checked()
    {
        var action = ShippedDefinitions.Payload("action", "maintenance-plan-create");
        Assert.Equal("action.steps", (string?)action["handler"]);
        Assert.Equal("MaintenancePlan.Create", (string?)action["permission"]);
        Assert.Equal("/p/maintenance-plans", (string?)action["redirect"]);
        Assert.Equal("Maintenance plan created.", (string?)action["success"]!["en"]);
        Assert.Empty(new StepsAction(Handlers(), null!).ValidateParameters((JsonObject)action["parameters"]!));
        Assert.Equal(new[] { "a", "s", "t", "r", "n", "plan" }, CreateSteps().OfType<JsonObject>().Select(s => (string)s["as"]!));

        var source = ShippedDefinitions.Payload("data-source", "maintenance-plan-form");
        Assert.Equal(StepsRowProvider.ProviderKey, (string?)source["provider"]);
        Assert.Equal("MaintenancePlan.Create", (string?)source["permission"]);
        Assert.Empty(new StepsRowProvider(Handlers()).ValidateParameters((JsonObject)source["parameters"]!));

        var form = ShippedDefinitions.Payload("form", "maintenance-plan-create");
        Assert.Equal("maintenance-plan-form", (string?)form["load"]!["source"]);
        Assert.Equal("param:id", (string?)form["load"]!["args"]!["id"]);
        // every value the source gives is a field of the form (or its id)
        var fields = form["fields"]!.AsArray().OfType<JsonObject>().Select(f => (string)f["name"]!).Append("id").ToHashSet(StringComparer.Ordinal);
        foreach (var column in (JsonObject)source["parameters"]!["row"]!) Assert.Contains(column.Key, fields);
    }

    [Fact]
    public void The_plan_takes_its_tag_strategy_and_assignment_from_the_assignment_never_from_the_form()
    {
        var plan = Step(CreateSteps(), "plan");
        Assert.Equal("record.create", (string?)plan["handler"]);
        Assert.Equal("work.pm-plan", (string?)plan["parameters"]!["recordType"]);
        Assert.Equal("create", (string?)plan["parameters"]!["gate"]);
        Assert.Equal("step:a.equipment", (string?)plan["values"]!["equipment"]);
        Assert.Equal("step:a.strategy", (string?)plan["values"]!["strategy"]);
        Assert.Equal("step:a.id", (string?)plan["values"]!["assignment"]);
        Assert.Equal("field:id", (string?)Step(CreateSteps(), "a")["values"]!["id"]);
        Assert.Equal("The assignment was not found.", (string?)Step(CreateSteps(), "a")["parameters"]!["missing"]!["en"]);
        // the assignment and its strategy are rows of the read-only models, read under the right of the page (not under MaintenanceStrategy.View)
        foreach (var steps in new[] { CreateSteps(), FormSteps() })
        {
            foreach (var (name, recordType) in new[] { ("a", "maintenance.strategy-assignment"), ("s", "maintenance.strategy") })
            {
                var read = Step(steps, name);
                Assert.Equal(("record.read", recordType, "MaintenancePlan.Create"), ((string?)read["handler"], (string?)read["parameters"]!["recordType"], (string?)read["parameters"]!["permission"]));
                Assert.NotNull(read["parameters"]!["missing"]!["fa"]);
            }
            Assert.Equal("step:a.strategy", (string?)Step(steps, "s")["values"]!["id"]);
        }

        // the title is unique among the active plans of the tag, the job plan is an active one, the number is PM-{tag}-{3 digits} of the tag's counter
        var unique = plan["parameters"]!["unique"]![0]!;
        Assert.Equal(new[] { "equipment", "title" }, unique["fields"]!.AsArray().Select(f => (string)f!));
        Assert.True((bool)unique["where"]!["is-active"]!);
        Assert.Equal("A plan with this title already exists for this equipment.", (string?)unique["message"]!["en"]);
        var model = ShippedDefinitions.Payload("model", "work.pm-plan");
        var fields = model["fields"]!.AsArray().OfType<JsonObject>().ToDictionary(f => (string)f["slug"]!);
        Assert.Equal("PM-{field:equipment.TagNumber}-{counter:MaintenancePlan:{field:equipment.TagNumber}:3}", (string?)fields["plan-number"]["numbering"]);
        Assert.True((bool)fields["job-plan"]["mustExist"]!["where"]!["IsActive"]!);
        Assert.Equal("The job plan was not found or is inactive.", (string?)fields["job-plan"]["mustExist"]!["message"]!["en"]);
        Assert.Equal("MaintenancePlan.Create", (string?)model["gates"]!["create"]!["permission"]);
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
    [InlineData("trigger", "Weekly", "The trigger type is not valid.")]
    [InlineData("interval", "0", "The interval must be greater than zero.")]
    [InlineData("interval", "-2", "The interval must be greater than zero.")]
    [InlineData("interval", "", "The interval must be greater than zero.")]
    [InlineData("due", "2020-01-01", "The next due date is in the past. Confirm explicitly to allow it.")]
    public void The_first_rules_refuse_with_the_old_text(string name, string? value, string expected)
        => Assert.Equal(expected, Refusal(Run(CreateSteps(), "r", With(Rules(), (name, value)))));

    [Fact]
    public void The_rules_are_asked_in_the_old_order_a_persian_title_counts_and_a_past_due_date_passes_when_confirmed()
    {
        // the reported defect: a negative interval and a due date of 2020: the interval rule answers first
        Assert.Equal("The interval must be greater than zero.", Refusal(Run(CreateSteps(), "r", With(Rules(), ("interval", "-2"), ("due", "2020-01-01")))));
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("due", "2020-01-01"), ("allowpast", "true"))).Ok);
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("title", "روغن‌کاری ماهانه"))).Ok);
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("status", "Approved"))).Ok);   // approved but not yet active is allowed
        // a meter plan has no calendar rules
        Assert.True(Run(CreateSteps(), "r", With(Rules(), ("trigger", "Meter"), ("interval", ""), ("due", "2020-01-01"))).Ok);
    }

    [Fact]
    public void The_meter_the_condition_based_the_schedule_and_the_job_plan_rules_refuse_with_the_old_text()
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

        Assert.Equal("The schedule policy is not valid.", Refusal(Run(CreateSteps(), "n", With(Rest(), ("mode", "Sliding")))));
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

        // no due date: now plus the interval (the time of day is kept, as the old service did)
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
    [InlineData(5, "A", "2")]         // 2.5 rounds to the even day, as Math.Round did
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

        // the failure mode is read only when the strategy names one; the criticality is the active one of the tag
        Assert.Equal("not isEmpty(steps.s['failure-mode'])", (string?)Step(FormSteps(), "f")["when"]);
        Assert.True((bool)Step(FormSteps(), "c")["parameters"]!["where"]!["IsActive"]!);
        Assert.Equal("literal:Fixed", (string?)ShippedDefinitions.Payload("data-source", "maintenance-plan-form")["parameters"]!["row"]!["scheduleMode"]);
    }

    [Fact]
    public void The_assignment_choices_are_the_active_assignments_of_usable_strategies_that_have_a_scheduled_task()
    {
        var source = ShippedDefinitions.Payload("data-source", "maintenance-plan-assignments");
        var list = (JsonObject)source["parameters"]!;
        Assert.Equal("record", (string?)source["provider"]);
        Assert.Equal("MaintenancePlan.Create", (string?)source["permission"]);
        Assert.Equal("maintenance.strategy-assignment", (string?)list["recordType"]);
        Assert.True((bool)list["allRows"]!);   // under the right of the source: the model does not name it
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(list));

        var where = (JsonObject)list["where"]!;
        Assert.True((bool)where["is-active"]!);
        Assert.Equal("Active", (string?)where["status"]);
        Assert.True((bool)where["strategy.is-active"]!);
        Assert.Equal(new[] { "Approved", "Active" }, where["strategy.status"]!["in"]!.AsArray().Select(s => (string)s!));
        Assert.Equal(new[] { "Preventive", "Predictive", "CBM", "FailureFinding" }, where["strategy.strategy-type"]!["in"]!.AsArray().Select(s => (string)s!));
        Assert.Equal("param:equipmentId?", (string?)where["equipment"]);
        Assert.Equal("param:strategyId?", (string?)where["strategy"]);
        Assert.Null(list["limit"]);   // SCRUM-1384: every row, paged

        // the failure mode and the equipment class are two rows away: the chained lookups read the key an earlier lookup gave
        var lookups = list["lookups"]!.AsArray().OfType<JsonObject>().ToDictionary(l => (string)l["name"]!);
        Assert.Equal(("version-number", "failure-mode"), ((string?)lookups["strategyType"]["columns"]!["strategyVersion"], (string?)lookups["strategyType"]["columns"]!["failureModeId"]));
        Assert.Equal(("entity:FailureMode", "failureModeId", "Name", "NameFa"), ((string?)lookups["failureModeName"]["target"], (string?)lookups["failureModeName"]["from"], (string?)lookups["failureModeName"]["label"], (string?)lookups["failureModeName"]["columns"]!["failureModeNameFa"]));
        Assert.Equal(("entity:EquipmentClass", "equipmentClassId", "Name"), ((string?)lookups["equipmentClass"]["target"], (string?)lookups["equipmentClass"]["from"], (string?)lookups["equipmentClass"]["label"]));

        // every label is read under the right of the page: a planner without MaintenanceStrategy.View, Equipment.View or the master data right sees the list as before
        Assert.All(lookups.Values, l => Assert.True(RecordLookups.UnderGrid(l)));

        // the failure mode shows its name, else its Persian name
        var computed = (JsonArray)list["computed"]!;
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["failureModeName"] = "Seal leakage", ["failureModeNameFa"] = "نشتی" }, new() { ["failureModeName"] = "", ["failureModeNameFa"] = "نشتی" }, new() { ["failureModeName"] = null, ["failureModeNameFa"] = null }
        };
        RecordReadColumns.FillComputed(rows, computed, new Dictionary<string, object?>(), [], DateTime.Now);
        Assert.Equal(new object?[] { "Seal leakage", "نشتی" }, rows.Take(2).Select(r => r["failureMode"]));
        Assert.True(string.IsNullOrEmpty((string?)rows[2]["failureMode"]));

        // the row keeps the names the page and the form link read
        var second = (JsonObject)list["as"]!;
        Assert.Equal(("id", "equipment", "strategy"), ((string?)second["maintenanceStrategyAssignmentId"], (string?)second["equipmentId"], (string?)second["maintenanceStrategyId"]));

        // the page binds the names the source gives, and opens the form of the picked assignment
        var page = JsonNode.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.maintenance-plan-assignments.json")))!["payload"]!["pages"]!["maintenance-plan-assignments"]!["payload"]!["args"]!;
        Assert.Equal("/d/maintenance-plan-assignments", (string?)page["url"]);
        Assert.Equal("maintenanceStrategyAssignmentId", (string?)page["idField"]);
        foreach (var column in page["columns"]!.AsArray().OfType<JsonObject>().Select(c => (string)c["key"]!).Where(k => !k.StartsWith('_')))
            Assert.Contains(column, lookups.Keys.Concat(lookups.Values.SelectMany(l => (l["columns"] as JsonObject ?? []).Select(c => c.Key))).Concat(computed.OfType<JsonObject>().Select(c => (string)c["name"]!)));
    }

    /// <summary>The owner's rule: a table a model uses is named by <c>storage.adopt.table</c> of a model, never by a row of the entity catalog. The rights are those the two rows had.</summary>
    [Theory]
    [InlineData("strategy", "MaintenanceStrategy", "MaintenanceStrategies", "MaintenanceStrategy.View")]
    [InlineData("strategy-assignment", "MaintenanceStrategyAssignment", "MaintenanceStrategyAssignments", "MaintenanceStrategy.View")]   // the plan form reads both under its own right (record.read permission, allRows of the choices)
    public void The_two_tables_are_models_and_no_catalog_rows(string slug, string entity, string table, string permission)
    {
        Assert.Null(EntityCatalog.Default().Get(entity));

        var type = ModelRecords.Parse("maintenance", slug, ShippedDefinitions.Payload("model", "maintenance." + slug));
        var adopt = (JsonObject)ShippedDefinitions.Payload("model", "maintenance." + slug)["adopt"]!;
        Assert.Equal((table, entity + "Id"), ((string?)adopt["table"]!["name"], (string?)adopt["table"]!["key"]));
        // the actions of the strategy page change them; nobody adds or removes a row through the model
        Assert.True((bool)adopt["write"]!);
        Assert.Subset(ShippedDefinitions.Payload("model", "maintenance." + slug)["derivedOff"]!.AsArray().Select(d => (string)d!).ToHashSet(), new HashSet<string> { "create", "edit", "delete" });
        Assert.False(type.RowAccessDefaultAll);   // no row for a reader without the right
        Assert.Equal(permission.Split(','), type.RowAccess!.Where(r => r.Permission is not null).Select(r => r.Permission!));
        Assert.DoesNotContain(type.RowAccess!, r => r.Everyone);
    }
}
