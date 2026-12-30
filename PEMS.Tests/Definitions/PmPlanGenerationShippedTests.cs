using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: work orders generated from maintenance plans, one plan, every due plan, and the due date of a floating plan: which plans, with which priority,
/// date and rights. The steps that work out values run as the engine runs them. No database.
/// </summary>
public sealed class PmPlanGenerationShippedTests
{
    private const string Generate = "maintenance-plan-generate-wo", GenerateDue = "maintenance-plan-generate-due", Follow = "maintenance-plan-follow-completion", Edit = "MaintenancePlan.Edit";
    private static readonly DateTime Now = new(2026, 10, 13, 10, 0, 0);

    private static JsonObject Parameters(string action) => (JsonObject)ShippedDefinitions.Payload("action", action)["parameters"]!;
    private static JsonObject Step(string action, string name) => Parameters(action)["steps"]!.AsArray().OfType<JsonObject>().Single(s => (string?)s["as"] == name);
    private static JsonObject Grid(string source) => (JsonObject)ShippedDefinitions.Payload("data-source", source)["parameters"]!;
    private static RecordModel Type(string model) => ModelRecords.Parse(model.Split('.')[0], model.Split('.')[1], ShippedDefinitions.Payload("model", model));
    private static string S(DateTime d) => d.ToString("s", CultureInfo.InvariantCulture);

    /// <summary>Runs one values.compute step of a shipped action: each value comes from the outputs given so far ("step:base.now"), else from <paramref name="given"/> by the name of the value.</summary>
    private static ActionOutcome Run(string action, string name, Dictionary<string, string?> given, Dictionary<string, IReadOnlyDictionary<string, string?>> done)
    {
        var step = Step(action, name);
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (value, source) in (JsonObject)step["values"]!)
        {
            var path = ((string)source!)["step:".Length..].Split('.', 2);
            values[value] = done.TryGetValue(path[0], out var returned) ? returned.GetValueOrDefault(path[1]) : given.GetValueOrDefault(value);
        }
        return new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", [], "tester", (JsonObject)step["parameters"]!.DeepClone()), default).GetAwaiter().GetResult();
    }

    private static Dictionary<string, string?> Plan(params (string Name, string? Value)[] changes)
    {
        var plan = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["domain"] = "Operations", ["own"] = "4", ["consequence"] = "Operational", ["hidden"] = "false", ["class"] = null, ["mode"] = "Fixed", ["interval"] = "30", ["due"] = "2020-01-01T00:00:00",
            ["ostatus"] = null, ["ointerval"] = null, ["onote"] = null, ["title"] = "Quarterly lubrication", ["text"] = null, ["skills"] = null, ["discipline"] = null, ["usable"] = null,
        };
        foreach (var (name, value) in changes) plan[name] = value;
        return plan;
    }

    /// <summary>What the value steps make of a plan at a given time: the values the work order and the plan are written with.</summary>
    private static IReadOnlyDictionary<string, string?> Made(DateTime now, Dictionary<string, string?> plan)
    {
        var done = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.Ordinal);
        foreach (var name in new[] { "base", "next", "late", "made" })
        {
            var outcome = Run(Generate, name, plan, done);
            Assert.True(outcome.Ok, name);
            done[name] = name == "base" ? new Dictionary<string, string?>(outcome.Returned!, StringComparer.Ordinal) { ["now"] = S(now) } : outcome.Returned!;
        }
        return done["made"];
    }

    [Fact]
    public void Generating_asks_the_edit_right_of_the_plan_at_every_step_and_a_failing_plan_is_undone_alone()
    {
        foreach (var key in new[] { Generate, GenerateDue, Follow }) Assert.Equal(Edit, (string?)ShippedDefinitions.Payload("action", key)["permission"]);

        // one plan is one transaction; the run over the due plans has none of its own, so a plan that fails is rolled back alone
        Assert.Null(Parameters(Generate)["transaction"]);
        Assert.False((bool)Parameters(GenerateDue)["transaction"]!);
        // whatever reads or writes for the plan names the right of the page
        foreach (var step in Parameters(Generate)["steps"]!.AsArray().OfType<JsonObject>().Where(s => (string?)s["handler"] is "record.read" or "record.createMany" or "workflow.start" or "record.update-where"))
            Assert.Equal(Edit, (string?)step["parameters"]!["permission"]);
    }

    [Fact]
    public void The_same_plans_are_free_for_one_generation_for_the_run_and_for_its_count()
    {
        var free = (JsonObject)Step(Generate, "plan")["parameters"]!["where"]!;
        var due = (JsonObject)Grid("maintenance-plan-due")["where"]!;
        var counted = (JsonObject)Step(GenerateDue, "waiting")["parameters"]!["measures"]![0]!["where"]!;
        Assert.True(JsonNode.DeepEquals(due, counted));
        var withoutDate = (JsonObject)due.DeepClone();
        Assert.Equal("$now", (string?)withoutDate["next-due-date"]!["lte"]);
        withoutDate.Remove("next-due-date");
        Assert.True(JsonNode.DeepEquals(free, withoutDate));

        // an order of the plan holds it until it is closed; completed still counts
        var open = ExpressionCompiler.Compile((string)free["notExists"]!["expr"]!, ["row"]);
        bool Holds(string status) => open.EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["status"] = status } }, Now));
        foreach (var status in new[] { "Open", "Assigned", "InProgress", "OnHold", "Completed" }) Assert.True(Holds(status), status);
        foreach (var status in new[] { "Closed", "Cancelled" }) Assert.False(Holds(status), status);
        Assert.True(RecordFilter.IsWhere(due));
        foreach (var source in new[] { "maintenance-plan-due", "maintenance-plan-floating" }) Assert.Equal(Edit, (string?)ShippedDefinitions.Payload("data-source", source)["permission"]);
    }

    [Theory]
    [InlineData("Safety", "A", "Critical")]
    [InlineData("Safety", "B", "High")]
    [InlineData("Safety", null, "High")]
    [InlineData("Environmental", "C", "High")]
    [InlineData("Hidden", "B", "High")]
    [InlineData("Operational", "A", "High")]
    [InlineData("Operational", "B", "Medium")]
    [InlineData("NonOperational", "C", "Low")]
    [InlineData("NonOperational", "A", "Medium")]
    [InlineData("non-operational", "C", "Low")]     // an old label counts as its code
    [InlineData("Economic", "C", "Low")]
    [InlineData("ایمنی", "B", "High")]
    [InlineData("زیست\u200cمحیطی", "B", "High")]
    [InlineData("محیط زیست", "B", "High")]
    [InlineData("غیر عملیاتی", "B", "Low")]
    [InlineData("something else", "B", "Medium")]
    [InlineData(null, null, "Medium")]
    public void The_priority_comes_from_the_consequence_and_the_criticality(string? consequence, string? criticality, string expected)
        => Assert.Equal(expected, Made(Now, Plan(("consequence", consequence), ("class", criticality)))["priority"]);

    [Theory]
    [InlineData("safety", "Safety")]
    [InlineData("ایمنی", "Safety")]
    [InlineData("environmental", "Environmental")]
    [InlineData("environment", "Environmental")]
    [InlineData("زیستمحیطی", "Environmental")]
    [InlineData("محیطزیست", "Environmental")]
    [InlineData("operational", "Operational")]
    [InlineData("production", "Operational")]
    [InlineData("عملیاتی", "Operational")]
    [InlineData("تولیدی", "Operational")]
    [InlineData("economic", "NonOperational")]
    [InlineData("nonoperational", "NonOperational")]
    [InlineData("اقتصادی", "NonOperational")]
    [InlineData("غیرعملیاتی", "NonOperational")]
    [InlineData("hidden", "Hidden")]
    [InlineData("پنهان", "Hidden")]
    public void An_old_consequence_label_gives_the_level_of_its_code(string label, string code)
        => Assert.Equal(Made(Now, Plan(("consequence", code)))["priority"], Made(Now, Plan(("consequence", label)))["priority"]);

    [Theory]
    [InlineData("Operational", "B", "High")]
    [InlineData("NonOperational", "A", "Critical")]
    public void A_hidden_failure_raises_the_priority_to_at_least_high(string consequence, string criticality, string expected)
        => Assert.Equal(expected, Made(Now, Plan(("consequence", consequence), ("class", criticality), ("hidden", "true")))["priority"]);

    [Fact]
    public void A_fixed_plan_goes_on_from_its_due_date_without_catching_up()
    {
        Assert.Equal(S(Now.AddDays(40)), Made(Now, Plan(("due", S(Now.AddDays(10)))))["due"]);

        // six years late: one work order and one jump, to the first date after now that stays in step with the old due date
        var next = DateTime.Parse(Made(Now, Plan())["due"]!, CultureInfo.InvariantCulture);
        Assert.True(next > Now && next <= Now.AddDays(30));
        Assert.Equal(0, (next - new DateTime(2020, 1, 1)).TotalDays % 30);

        // the time of day counts: a next date earlier today is over, one later today is not
        Assert.Equal(S(Now.AddHours(-1).AddDays(30)), Made(Now, Plan(("due", S(Now.AddHours(-1).AddDays(-30)))))["due"]);
        Assert.Equal(S(Now.AddHours(1)), Made(Now, Plan(("due", S(Now.AddHours(1).AddDays(-30)))))["due"]);
        Assert.Equal(S(Now.AddHours(1)), Made(Now, Plan(("due", S(Now.AddHours(1).AddDays(-60)))))["due"]);
        Assert.Equal(S(Now.AddDays(30)), Made(Now, Plan(("due", S(Now.AddDays(-30)))))["due"]);   // exactly now is over
    }

    [Fact]
    public void A_floating_plan_and_a_plan_without_an_interval_keep_their_due_date()
    {
        Assert.Equal("2020-01-01T00:00:00", Made(Now, Plan(("mode", "Floating")))["due"]);
        Assert.Equal("2020-01-01T00:00:00", Made(Now, Plan(("interval", null)))["due"]);
        Assert.Equal("2020-01-01T00:00:00", Made(Now, Plan(("interval", "0")))["due"]);
    }

    [Theory]
    [InlineData("Approved", "10", 10)]
    [InlineData("Approved", null, 30)]
    [InlineData("Approved", "0", 30)]
    [InlineData("Pending", "10", 30)]
    public void The_interval_is_the_approved_override_else_the_one_of_the_plan(string status, string? interval, int days)
    {
        Assert.Equal(S(Now.AddDays(-1).AddDays(days)), Made(Now, Plan(("due", S(Now.AddDays(-1))), ("ostatus", status), ("ointerval", interval)))["due"]);
        // the same rule moves a floating plan
        var follow = Run(Follow, "base", Plan(("ostatus", status), ("ointerval", interval), ("done", "2026-10-01T00:00:00")), new());
        Assert.Equal(days.ToString(CultureInfo.InvariantCulture), follow.Returned!["interval"]);
    }

    [Fact]
    public void The_description_holds_the_plan_the_approved_note_and_the_skills()
    {
        Assert.Equal("Quarterly lubrication", Made(Now, Plan())["description"]);
        Assert.Equal("Quarterly lubrication - All bearings | Use oil B | Skills: Vibration analyst",
            Made(Now, Plan(("text", "All bearings"), ("ostatus", "Approved"), ("onote", "Use oil B"), ("skills", "Vibration analyst")))["description"]);
        Assert.Equal("Quarterly lubrication", Made(Now, Plan(("ostatus", "Pending"), ("onote", "Use oil B"), ("skills", " ")))["description"]);   // a note that waits for approval is not used
    }

    [Fact]
    public void The_responsible_discipline_is_the_active_one_of_the_strategy()
    {
        var active = Made(Now, Plan(("discipline", "7"), ("usable", "true")));
        Assert.Equal(("7", "Maintenance"), (active["discipline"], active["organization"]));
        var inactive = Made(Now, Plan(("discipline", "7"), ("usable", "false")));
        Assert.Equal(("", ""), (inactive["discipline"], inactive["organization"]));
        var none = Made(Now, Plan());
        Assert.Equal(("", ""), (none["discipline"], none["organization"]));
    }

    [Theory]
    [InlineData(null, "4")]
    [InlineData("Operations", "")]
    public void A_user_without_a_domain_or_a_discipline_generates_nothing(string? domain, string own)
    {
        var refused = Run(Generate, "base", Plan(("domain", domain), ("own", own)), new());
        Assert.False(refused.Ok);
        Assert.Equal("Your organization domain / discipline is not defined; the generated Work Orders cannot be governed and will not be able to progress.", refused.FormError!.Texts["en"]);
        // the run over the due plans says it once, and only when a plan is due (it was no refusal when nothing was generated)
        Assert.False(Run(GenerateDue, "check", new() { ["plans"] = "2", ["domain"] = domain, ["own"] = own }, new()).Ok);
        Assert.True(Run(GenerateDue, "check", new() { ["plans"] = "0", ["domain"] = domain, ["own"] = own }, new()).Ok);
        Assert.True(Run(GenerateDue, "check", new() { ["plans"] = "2", ["domain"] = "Operations", ["own"] = "4" }, new()).Ok);
    }

    [Fact]
    public void The_order_of_a_plan_passes_its_own_gate_and_takes_its_number_and_first_status_from_the_model()
    {
        var order = Step(Generate, "order");
        Assert.Equal("fromPlan", (string?)order["parameters"]!["gate"]);
        // SCRUM-1350: the status is not written here, creating the record starts its flow in the first status
        Assert.Null(order["parameters"]!["defaults"]?["status"]);
        Assert.Equal("created", InMemoryFlowBook.Flow("work.work-order").Initial!.Slug);
        var map = (JsonObject)order["parameters"]!["map"]!;
        Assert.Equal("step:plan.next-due-date", (string?)order["values"]![map.Single(m => (string?)m.Value == "due-date").Key]);   // the date this work covers, before the plan moves on
        Assert.DoesNotContain(map, m => (string?)m.Value == "work-order-number");
        foreach (var model in new[] { "work.work-order", "work.work-order-status" })
            Assert.Equal(Edit, (string?)ShippedDefinitions.Payload("model", model)["gates"]!["fromPlan"]!["permission"]);
    }

    [Theory]
    [InlineData("tasks", "work.order-task", "work.job-plan-task")]
    [InlineData("skills", "work.order-skill", "work.job-plan-skill")]
    [InlineData("materials", "work.work-order-material", "work.job-plan-material")]
    public void The_job_plan_is_copied_under_the_right_of_the_action_and_written_only_by_who_edits_it(string name, string target, string from)
    {
        var parameters = (JsonObject)Step(Generate, name)["parameters"]!;
        // the rows of the job plan of this plan, read under the right of the action and not under JobPlan.View; a user without it is refused by the step
        Assert.Equal((from, Edit), ((string?)parameters["source"]!["model"], (string?)parameters["source"]!["permission"]));

        // record.createFrom copies the active rows only: a task has the flag, a skill and a material have none (every row counts as active)
        var adopt = ShippedDefinitions.Payload("model", from)["adopt"]!;
        Assert.Equal(name == "tasks" ? "IsActive" : null, (string?)adopt["system"]!["is-active"]);
        // the pages of the job plan write the table through the model, each write under the edit right of the job plan
        Assert.Equal(["JobPlan.Edit", "JobPlan.Edit"], ((JsonObject)ShippedDefinitions.Payload("model", from)["gates"]!).Select(g => (string?)g.Value!["permission"]));
        var (own, copied) = (Type(target), Type(from));
        Assert.All(((JsonObject)parameters["map"]!), m => { Assert.NotNull(copied.Field(m.Key)); Assert.NotNull(own.Field((string)m.Value!)); });
    }

    [Theory]
    [InlineData("2026-10-01T00:00:00", null, "30", "true", "2026-10-31T00:00:00")]
    [InlineData("2026-10-21T08:30:00", "2026-10-01T00:00:00", "30", "true", "2026-11-20T08:30:00")]
    [InlineData("2026-10-01T00:00:00", "2026-10-01T00:00:00", "30", "false", "2026-10-31T00:00:00")]   // followed already
    [InlineData("2026-10-01T00:00:00", null, null, "false", "")]
    [InlineData(null, null, "30", "false", "")]
    public void A_floating_plan_follows_the_date_its_work_was_completed(string? completed, string? followed, string? interval, string newer, string due)
    {
        var plan = Plan(("done", completed), ("last", followed), ("interval", interval));
        var done = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.Ordinal) { ["base"] = Run(Follow, "base", plan, new()).Returned! };
        var next = Run(Follow, "next", plan, done);
        Assert.True(next.Ok);
        Assert.Equal((newer, due), (next.Returned!["newer"], next.Returned["due"]));
    }

    [Fact]
    public void The_strategy_of_a_plan_is_a_read_only_view_for_the_generation()
    {
        var model = ShippedDefinitions.Payload("model", "work.plan-strategy");
        Assert.Equal("MaintenanceStrategies", (string?)model["adopt"]!["table"]!["name"]);
        Assert.Null(model["adopt"]!["write"]);
        Assert.Equal([Edit], model["rowAccess"]!["rules"]!.AsArray().Select(r => (string?)r!["permission"]));
    }
}
