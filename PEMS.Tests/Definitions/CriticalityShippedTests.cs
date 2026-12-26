using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1090: the criticality assessment, its evidence, its review and the published criticality of an equipment are SHIPPED definitions; CriticalityAssessmentService and the operations
/// CriticalityAssessment.* and EquipmentCriticality.* are deleted. Spec tests on the shipped definitions for what the old code did. Pure: no database.
/// </summary>
public sealed class CriticalityShippedTests
{
    private static JsonArray Steps(string action) => (JsonArray)ShippedSettings.Filled(ShippedDefinitions.Payload("action", action))["parameters"]!["steps"]!;

    private static JsonObject Step(string action, string name) => Steps(action).OfType<JsonObject>().Single(s => (string?)s["as"] == name);

    private static ActionOutcome Compute(string action, string step, params (string Name, string? Value)[] values)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal), "en", [], "sara", (JsonObject)Step(action, step)["parameters"]!.DeepClone()), CancellationToken.None).GetAwaiter().GetResult();

    [Theory]
    [InlineData("reliability", "criticality-assessment", "CriticalityAssessments")]
    [InlineData("reliability", "criticality-evidence", "CriticalityAssessmentEvidences")]
    [InlineData("assets", "equipment-criticality", "EquipmentCriticalities")]
    public void The_models_stand_on_the_tables_the_service_wrote(string module, string model, string table)
    {
        var payload = ShippedDefinitions.Payload("model", module + "." + model);

        Assert.Equal(table, (string?)payload["adopt"]!["table"]!["name"]);
        Assert.NotEmpty(ModelRecords.Parse(module, model, payload).Fields);
    }

    [Theory]
    [InlineData("criticality-assessment-create", "CriticalityAssessment.Create")]
    [InlineData("criticality-assessment-set-scores", "CriticalityAssessment.Edit")]
    [InlineData("criticality-assessment-add-evidence", "CriticalityAssessment.Edit")]
    [InlineData("criticality-assessment-submit", "CriticalityAssessment.Edit")]
    [InlineData("criticality-assessment-approve", "CriticalityAssessment.Approve")]
    [InlineData("criticality-assessment-reject", "CriticalityAssessment.Approve")]
    [InlineData("equipment-criticality-assess", "EquipmentCriticality.Create")]
    public void Each_action_asks_the_right_the_old_operation_asked_and_calls_no_code(string action, string permission)
    {
        Assert.Equal(permission, (string?)ShippedDefinitions.Payload("action", action)["permission"]);
        Assert.DoesNotContain(Steps(action), s => (string)s!["handler"]! is "operation.invoke");
    }

    [Theory]
    [InlineData("criticality-assessment-queue", "CriticalityAssessment.View")]
    [InlineData("criticality-assessment-head", "CriticalityAssessment.View")]
    [InlineData("criticality-assessment-history", "CriticalityAssessment.View")]
    [InlineData("criticality-assessment-evidence", "CriticalityAssessment.View")]
    [InlineData("criticality-assessment-dashboard", "CriticalityAssessment.View")]
    [InlineData("equipment-criticality-list", "EquipmentCriticality.View")]
    [InlineData("equipment-criticality-counts", "EquipmentCriticality.View")]
    public void Each_source_asks_the_view_right_and_reads_no_operation(string source, string permission)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);

        Assert.Equal(permission, (string?)payload["permission"]);
        Assert.NotEqual("operation", (string?)payload["provider"]);
    }

    [Theory]
    [InlineData("draft", "3", "4", "5", true)]
    [InlineData("draft", null, null, null, true)]
    [InlineData("draft", "0", "4", "5", false)]
    [InlineData("draft", "3", "6", "5", false)]
    [InlineData("under-review", "3", "4", "5", false)]
    [InlineData("approved", "3", "4", "5", false)]
    public void Only_a_draft_is_scored_and_each_score_is_from_one_to_five(string state, string? safety, string? production, string? environment, bool ok)
        => Assert.Equal(ok, Compute("criticality-assessment-set-scores", "c", ("state", state), ("status", state), ("safety", safety), ("production", production), ("environment", environment)).Ok);

    [Theory]
    [InlineData("draft", "Measured", true)]
    [InlineData("under-review", "Measured", true)]
    [InlineData("draft", null, false)]
    [InlineData("approved", "Measured", false)]
    [InlineData("superseded", "Measured", false)]
    public void Evidence_needs_a_description_and_an_assessment_that_is_not_closed(string state, string? text, bool ok)
        => Assert.Equal(ok, Compute("criticality-assessment-add-evidence", "c", ("state", state), ("status", state), ("text", text), ("source", null)).Ok);

    [Fact]
    public void Evidence_without_a_source_type_is_Other()
        => Assert.Equal("Other", Compute("criticality-assessment-add-evidence", "c", ("state", "draft"), ("status", "DRAFT"), ("text", "x"), ("source", null)).Returned!["source"]);

    [Theory]
    [InlineData("draft", "3", "true", true)]
    [InlineData("draft", null, "true", false)]
    [InlineData("draft", "3", "false", false)]
    [InlineData("under-review", "3", "true", false)]
    public void Review_needs_a_draft_with_every_score_and_an_evidence(string state, string? environment, string evidence, bool ok)
        => Assert.Equal(ok, Compute("criticality-assessment-submit", "c", ("state", state), ("status", state), ("safety", "3"), ("production", "3"), ("environment", environment), ("evidence", evidence)).Ok);

    private static ActionOutcome Approve(string state = "under-review", string preparer = "ali", string? environment = "2", string safety = "1")
        => Compute("criticality-assessment-approve", "c", ("state", state), ("status", state), ("preparer", preparer), ("actor", "sara"), ("version", "PEMS-CRIT-1.0"), ("id", "7"), ("safety", safety), ("production", "1"), ("environment", environment));

    [Fact]
    public void Another_person_approves_a_reviewed_assessment_with_every_score()
    {
        Assert.True(Approve().Ok);
        Assert.False(Approve(state: "draft").Ok);
        Assert.False(Approve(preparer: "SARA").Ok);   // separation of duties, whatever the case of the name
        Assert.False(Approve(environment: null).Ok);
    }

    [Theory]
    [InlineData("5", "A", "High")]
    [InlineData("4", "A", "High")]
    [InlineData("3", "B", "Medium")]
    [InlineData("2", "C", "Low")]
    [InlineData("1", "C", "Low")]
    public void The_highest_score_gives_the_published_class_and_risk(string top, string expected, string risk)
    {
        var approved = Approve(environment: "1", safety: top).Returned!;
        Assert.Equal(top, approved["top"]);
        Assert.Equal($"Score {top}/5 (Framework PEMS-CRIT-1.0)", approved["safety"]);
        Assert.StartsWith("Published from approved Criticality Assessment #7 (approved by sara on ", approved["note"]);

        var published = Compute("criticality-assessment-approve", "k", ("top", approved["top"])).Returned!;
        Assert.Equal(expected, published["class"]);
        Assert.Equal(risk, published["risk"]);
    }

    [Theory]
    [InlineData("criticality-assessment-approve")]
    [InlineData("equipment-criticality-assess")]
    public void The_active_criticality_is_closed_before_the_new_one_is_written(string action)
    {
        var names = Steps(action).Select(s => (string?)s!["as"]).ToList();
        var old = Step(action, "old");

        Assert.True(names.IndexOf("old") < names.IndexOf("new"));
        Assert.Equal("assets.equipment-criticality", (string?)old["parameters"]!["recordType"]);
        Assert.Equal("""{"equipment":"param:equipment","is-active":true}""", old["parameters"]!["where"]!.ToJsonString());
        Assert.Equal("false", (string?)old["parameters"]!["set"]!["is-active"]);
    }

    [Fact]
    public void A_new_assessment_needs_active_equipment_without_an_open_assessment()
    {
        Assert.Equal(["q", "open", "one", "new"], Steps("criticality-assessment-create").Select(s => (string?)s!["as"]));
        Assert.True((bool)Step("criticality-assessment-create", "q")["parameters"]!["where"]!["is-active"]!);
        Assert.Equal("""["draft","under-review"]""", Step("criticality-assessment-create", "open")["parameters"]!["where"]!["state"]!["in"]!.ToJsonString());
        Assert.False(Compute("criticality-assessment-create", "one", ("found", "true")).Ok);
        Assert.True(Compute("criticality-assessment-create", "one", ("found", "false")).Ok);
    }

    [Fact]
    public void An_approval_supersedes_the_earlier_approved_assessment_of_the_same_equipment()
    {
        var approve = ShippedDefinitions.ContainerPayload("flow", "reliability.criticality-assessment")["transitions"]!.AsArray().OfType<JsonObject>().Single(t => (string?)t["slug"] == "approve");
        var others = approve["effects"]!.AsArray().OfType<JsonObject>().Where(e => (string?)e["kind"] == "update-records").ToList();

        Assert.Equal(2, others.Count);
        Assert.All(others, e => { Assert.True((bool)e["exceptSelf"]!); Assert.Equal("approved", (string?)e["where"]!["state"]); Assert.Equal("equipment", (string?)e["match"]!["equipment"]); });
        Assert.Equal("record.id", (string?)others[0]["set"]!["superseded-by"]);
        Assert.Equal("supersede", (string?)others[1]["transition"]);
    }
}
