using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1089: the FMEA and RCM analyses, their items and decisions are the SHIPPED models and flows <c>reliability.fmea-*</c> and <c>reliability.rcm-*</c>; FMEAService, RCMService,
/// RcmOperationalBridgeService and the operations RcmFmea and RcmFmeaPage are deleted. Spec tests on the shipped definitions for what the old code did: the lifecycle, the rights, only a
/// draft takes items, readiness is worked out from what is recorded, an approved decision becomes a strategy once and only for the right class. Pure: no database.
/// </summary>
public sealed class RcmFmeaShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    private static JsonArray Steps(string action) => (JsonArray)ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!;

    private static JsonObject Step(string action, string name) => Steps(action).OfType<JsonObject>().Single(s => (string?)s["as"] == name);

    private static ActionOutcome Compute(string action, string step, params (string Name, string? Value)[] values)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal), "en", [], "sara", (JsonObject)Step(action, step)["parameters"]!.DeepClone()), CancellationToken.None).Result;

    private static bool Runs(string action, string step, Dictionary<string, string?> returned)
        => StepsAction.Runs((string)Step(action, step)["when"]!, new Dictionary<string, string?>(), returned);

    [Theory]
    [InlineData("reliability", "fmea-analysis", "FMEAAnalyses")]
    [InlineData("reliability", "fmea-item", "FMEAItems")]
    [InlineData("reliability", "rcm-analysis", "RCMAnalyses")]
    [InlineData("reliability", "rcm-decision", "RCMDecisions")]
    [InlineData("maintenance", "strategy", "MaintenanceStrategies")]
    [InlineData("maintenance", "strategy-history", "MaintenanceStrategyHistories")]
    [InlineData("maintenance", "strategy-assignment", "MaintenanceStrategyAssignments")]
    [InlineData("maintenance", "activity", "MaintenanceActivities")]
    [InlineData("assets", "equipment-class", "EquipmentClasses")]
    public void The_models_stand_on_the_tables_the_services_wrote_and_their_module_lists_them(string module, string model, string table)
    {
        var key = module + "." + model;
        var payload = ShippedDefinitions.Payload("model", key);

        Assert.Equal(table, (string?)payload["adopt"]!["table"]!["name"]);
        Assert.NotEmpty(ModelRecords.Parse(module, model, payload).Fields);
    }

    [Theory]
    [InlineData("rcm-fmea-create-draft", "RCMFMEA.Edit")]
    [InlineData("rcm-fmea-add-item", "RCMFMEA.Edit")]
    [InlineData("rcm-fmea-submit", "RCMFMEA.Edit")]
    [InlineData("rcm-fmea-approve", "RCMFMEA.Approve")]
    [InlineData("rcm-fmea-reject", "RCMFMEA.Approve")]
    [InlineData("rcm-add-decision", "RCMFMEA.Edit")]
    [InlineData("rcm-decision-approve", "RCMFMEA.Approve")]
    [InlineData("rcm-decision-apply", "RCMFMEA.Approve")]
    public void Each_action_asks_the_right_the_old_operation_asked_and_calls_no_code(string action, string permission)
    {
        var payload = ShippedDefinitions.Payload("action", action);

        Assert.Equal(permission, (string?)payload["permission"]);
        Assert.All((JsonArray)payload["parameters"]!["steps"]!, s => Assert.Contains((string)s!["handler"]!, Handlers));
        Assert.DoesNotContain("operation.invoke", payload.ToJsonString());
    }

    private static readonly string[] Handlers = ["record.read", "record.create", "record.save", "record.update", "values.compute", "workflow.transition"];

    [Theory]
    [InlineData("reliability.fmea-analysis")]
    [InlineData("reliability.rcm-analysis")]
    public void An_analysis_goes_from_draft_over_review_to_approved_and_a_new_approval_supersedes_the_old_one(string flow)
    {
        var payload = ShippedDefinitions.ContainerPayload("flow", flow);
        var moves = payload["transitions"]!.AsArray().OfType<JsonObject>().ToDictionary(t => (string)t["slug"]!);

        Assert.Equal("draft", (string?)payload["statuses"]!.AsArray().Single(s => (bool?)s!["initial"] == true)!["slug"]);
        Assert.Equal(("draft", "under-review"), Move(moves["submit"]));
        Assert.Equal(("under-review", "approved"), Move(moves["approve"]));
        Assert.Equal(("under-review", "draft"), Move(moves["reject"]));
        Assert.Equal(("approved", "superseded"), Move(moves["supersede"]));

        var effects = moves["approve"]["effects"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.Contains(effects, e => (string?)e["field"] == "approved-by" && (string?)e["value"] == "user.name");
        Assert.Contains(effects, e => (string?)e["field"] == "approved-at" && (string?)e["value"] == "now()");
        var others = effects.Where(e => (string?)e["kind"] == "update-records").ToList();
        Assert.All(others, e => Assert.Equal((flow, "approved", true), ((string)e["model"]!, (string)e["where"]!["state"]!, (bool)e["exceptSelf"]!)));
        Assert.All(others, e => Assert.Equal("equipment-class", (string?)e["match"]!["equipment-class"]));
        Assert.Contains(others, e => (string?)e["transition"] == "supersede");
    }

    private static (string, string) Move(JsonObject transition) => ((string)transition["from"]!.AsArray().Single()!, (string)transition["to"]!);

    [Fact]
    public void The_revision_counts_on_within_the_class()
    {
        foreach (var model in new[] { "fmea-analysis", "rcm-analysis" })
        {
            var revision = ShippedDefinitions.Payload("model", "reliability." + model)["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "revision")!;
            Assert.Equal("equipment-class", (string?)revision["default"]!["next"]!["scope"]!.AsArray().Single());
        }
    }

    [Theory]
    [InlineData("rcm-fmea-add-item")]
    [InlineData("rcm-add-decision")]
    public void Only_a_draft_takes_a_new_line(string action)
    {
        Assert.True(Compute(action, "draft", ("state", "draft"), ("status", "DRAFT")).Ok);
        var refused = Compute(action, "draft", ("state", "approved"), ("status", "APPROVED"));
        Assert.False(refused.Ok);
        Assert.Contains("'APPROVED'", refused.FormError!.Texts["en"]);
    }

    // ---------- readiness ----------

    private static Dictionary<string, object?> Readiness(int equipment, int modes = 0, int functions = 0, int causes = 0, int effects = 0, int consequences = 0, int activities = 0, int strategies = 0, int fmea = 0, int rcm = 0)
    {
        var stages = (JsonArray)ShippedDefinitions.Payload("data-source", "rcm-fmea-readiness")["parameters"]!["stages"]!;
        Dictionary<string, object?> One(params (string, object?)[] c) => c.ToDictionary(x => x.Item1, x => x.Item2);
        var joined = new Dictionary<int, List<Dictionary<string, object?>>>();
        for (var i = 0; i < stages.Count; i++)
            if (stages[i]!["join"] is JsonObject join)
                joined[i] = [(string)join["source"]! switch
                {
                    "rcm-class-equipment" => One(("equipmentClassId", 1), ("count", equipment)),
                    "rcm-class-functions" => One(("equipmentClassId", 1), ("count", functions)),
                    "rcm-class-modes" => One(("classId", 1), ("modes", modes), ("effects", effects), ("consequences", consequences)),
                    "rcm-class-causes" => One(("classId", 1), ("causes", causes)),
                    "rcm-class-activities" => One(("classId", 1), ("activities", activities)),
                    "rcm-strategy-type-total" => One(("total", strategies)),
                    "rcm-class-fmea-counts" => One(("equipment-class", 1), ("approved", fmea), ("draft", 0)),
                    "rcm-class-rcm-counts" => One(("equipment-class", 1), ("approved", rcm), ("draft", 0)),
                    var other => throw new InvalidOperationException("A source this test does not know: " + other),
                }];
        return Assert.Single(RowsPipelineStages.Run(stages, [One(("id", 1), ("code", "PUMP"), ("name", "Pump"))], joined, new Dictionary<string, object?>(), Now));
    }

    [Fact]
    public void Readiness_is_worked_out_from_what_is_recorded_and_never_from_the_class_alone()
    {
        static (object?, object?) Of(Dictionary<string, object?> r) => (r["fmeaReadiness"], r["rcmReadiness"]);

        Assert.Equal(("NOT_APPLICABLE", "NOT_APPLICABLE"), Of(Readiness(0, modes: 3, fmea: 1)));
        Assert.Equal(("INSUFFICIENT_DATA", "INSUFFICIENT_DATA"), Of(Readiness(1)));
        Assert.Equal(("PARTIALLY_READY", "INSUFFICIENT_DATA"), Of(Readiness(1, modes: 2, functions: 1, causes: 1, effects: 1)));
        Assert.Equal(("READY", "INSUFFICIENT_DATA"), Of(Readiness(1, 2, 1, 1, 1, 1, activities: 1, strategies: 7)));
        Assert.Equal(("READY", "PARTIALLY_READY"), Of(Readiness(1, 2, 1, 1, 1, 1, activities: 0, strategies: 7, fmea: 1, rcm: 1)));   // no activity of the class: no strategy type to decide with
        Assert.Equal(("READY", "PARTIALLY_READY"), Of(Readiness(1, 2, 1, 1, 1, 1, activities: 1, strategies: 7, fmea: 1)));
        Assert.Equal(("READY", "READY"), Of(Readiness(1, 2, 1, 1, 1, 1, activities: 1, strategies: 7, fmea: 1, rcm: 1)));
    }

    // ---------- an approved decision applied to a tag ----------

    private static ActionOutcome Kind(string state = "approved", string own = "4", string of = "4", string? code = null, string? decision = null, string? consequence = null)
        => Compute("rcm-decision-apply", "k", ("own", own), ("of", of), ("code", code), ("decision", decision), ("consequence", consequence), ("status", state));

    [Fact]
    public void Only_an_approved_decision_of_the_class_of_the_tag_is_applied()
    {
        Assert.True(Kind(decision: "PM").Ok);
        foreach (var (state, shown) in new[] { ("draft", "DRAFT"), ("retired", "RETIRED") })   // SCRUM-1417: the status the decision has, in both languages, not a fixed word
            Assert.All(Kind(state: state, decision: "PM").FormError!.Texts, text => Assert.EndsWith(": " + shown + ").", text.Value));
        Assert.Contains("class", Kind(own: "5", decision: "PM").FormError!.Texts["en"]);
    }

    [Theory]
    [InlineData("PDM", null, "Predictive")]
    [InlineData("cbm", "PM", "CBM")]
    [InlineData(null, "اصلاحی", "Corrective")]
    [InlineData(null, "RUN_TO_FAILURE", "RunToFailure")]
    [InlineData(null, "FAILURE_FINDING", "FailureFinding")]
    [InlineData(null, "REDESIGN", "Redesign")]
    [InlineData(null, "PREVENTIVE", "Preventive")]
    public void The_strategy_type_is_the_code_of_the_catalogue_else_the_decision_type(string? code, string? decision, string expected)
    {
        var values = Kind(code: code, decision: decision).Returned!;
        Assert.Equal(expected, values["fromCode"] is { Length: > 0 } own ? own : values["fromDecision"]);
    }

    [Theory]
    [InlineData("Safety", "Safety")]
    [InlineData("Environmental", "Environmental")]
    [InlineData("Economic", "NonOperational")]
    [InlineData("Hidden", "Hidden")]
    [InlineData("Production", "Operational")]
    [InlineData(null, "Operational")]
    public void The_consequence_has_one_name_in_the_strategy(string? given, string expected) => Assert.Equal(expected, Kind(decision: "PM", consequence: given).Returned!["consequence"]);

    [Fact]
    public void Run_to_failure_and_corrective_are_refused_for_safety_environment_and_hidden_failures()
    {
        ActionOutcome Rule(string type, string consequence) => Compute("rcm-decision-apply", "z", ("type", type), ("other", null), ("consequence", consequence), ("shown", type), ("actor", "sara"), ("id", "12"),
            ("by", "omid"), ("at", "2026-12-01T08:30:00"), ("why", "High risk."));

        foreach (var consequence in new[] { "Safety", "Environmental", "Hidden" })
            foreach (var type in new[] { "RunToFailure", "Corrective" })
                Assert.Contains("SAE JA1011", Rule(type, consequence).FormError!.Texts["en"]);
        var fine = Rule("RunToFailure", "Operational");
        Assert.True(fine.Ok);
        Assert.Equal("Applied by sara from RCM Decision #12 (approved by omid on 2026-12-01). High risk.", fine.Returned!["note"]);
        Assert.Equal("true", Rule("Preventive", "Hidden").Returned!["hidden"]);
        Assert.False(Rule("", "Operational").Ok);   // no strategy type at all
    }

    [Fact]
    public void Applied_twice_nothing_is_made_twice()
    {
        static Dictionary<string, string?> After(string step, string found) => new() { [step + ".found"] = found, ["t.id"] = "3" };

        foreach (var (read, create) in new[] { ("s", "ns"), ("s", "nh"), ("p", "np") })
        {
            Assert.True((bool)Step("rcm-decision-apply", read)["parameters"]!["optional"]!);
            Assert.True(Runs("rcm-decision-apply", create, After(read, "false")));
            Assert.False(Runs("rcm-decision-apply", create, After(read, "true")));
        }
        Assert.Equal("keep", (string?)Step("rcm-decision-apply", "g")["parameters"]!["onExisting"]);   // the assignment that is there stays
        Assert.True(Runs("rcm-decision-apply", "up", After("p", "true")));   // the plan that is there is brought up to date
        Assert.False(Runs("rcm-decision-apply", "up", After("p", "false")));
        var strategy = Step("rcm-decision-apply", "s")["parameters"]!;
        Assert.Equal(["equipment-class", "failure-mode", "strategy-type"], strategy["match"]!.AsObject().Select(m => m.Key));
        Assert.Equal(["Active", "Approved"], strategy["where"]!["status"]!["in"]!.AsArray().Select(v => (string?)v));
    }

    [Fact]
    public void A_decision_without_a_template_makes_no_plan()
    {
        var none = new Dictionary<string, string?> { ["d.pm-template"] = "", ["g.id"] = "5" };   // the template step did not run, so it returned nothing
        Assert.False(Runs("rcm-decision-apply", "t", none));
        Assert.False(Runs("rcm-decision-apply", "p", none));
        Assert.False(Runs("rcm-decision-apply", "up", none));
        Assert.False(Runs("rcm-decision-apply", "np", none));
    }

    [Fact]
    public void The_family_of_a_strategy_is_a_new_identifier_for_each_row_and_no_posted_text_is_read_as_one()
    {
        var family = ModelRecords.Parse("maintenance", "strategy", ShippedDefinitions.Payload("model", "maintenance.strategy")).Field("family-id")!;
        var token = JsonValue.Create(RecordValues.GuidDefault);

        var first = RecordValues.Default(family, token, "sara");
        Assert.True(Guid.TryParse((string)first!, out _));
        Assert.NotEqual(first, RecordValues.Default(family, token, "sara"));
        Assert.Equal("x", RecordValues.Default(family, JsonValue.Create("x"), "sara"));
    }
}
