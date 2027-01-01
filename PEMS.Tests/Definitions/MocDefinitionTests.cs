using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (MOC pilot): rules of the old MOC code that live in the shipped MOC definitions.</summary>
public sealed class MocDefinitionTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static JsonObject Model() => JsonNode.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..",
        "PEMS.Persistence", "Definitions", "System", "model", "core", "moc.change.json"))))!["payload"]!.AsObject();

    [Fact]
    public void The_risk_assessment_needs_its_text_before_the_step_moves_the_status()
    {
        // the old AssessRiskAsync refused an empty text before anything else; the steps run in one transaction, so the refusal also leaves the status alone
        var steps = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", "moc-assess-risk")["parameters"]!["steps"]!.AsArray();
        Assert.Equal("record.update", (string?)steps[0]!["handler"]);
        Assert.Contains("risk-assessment-text", steps[0]!["parameters"]!["required"]!.AsArray().Select(n => (string?)n));
        Assert.Equal("workflow.transition", (string?)steps[1]!["handler"]);
        Assert.Equal("literal:assess", (string?)steps[1]!["values"]!["transition"]);
    }

    [Theory]
    [InlineData("EngineeringSupervisor", "pending-approval", true, false)]
    [InlineData("EngineeringSupervisor", "pending-senior-approval", false, false)]
    [InlineData("EngineeringManager", "pending-senior-approval", true, false)]
    [InlineData("EngineeringManager", "senior-approved", false, true)]
    [InlineData("QAManager", "pending-closure", false, true)]
    [InlineData("QAManager", "senior-approved", false, false)]
    [InlineData("QAManager", "pending-closure", false, false, "high")]
    [InlineData("EngineeringManager", "pending-closure", false, true, "high")]
    [InlineData("ContractManager", "pending-approval", false, false)]
    public void The_page_of_a_change_offers_approval_and_closing_to_the_roles_of_the_step(string role, string status, bool decides, bool closes,
        string risk = "low")
    {
        var computed = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("data-source", "moc-head")["parameters"]!["computed"]!.AsArray();
        computed.Remove(computed.Single(c => (string?)c!["gate"] == "implementer"));   // the gate itself is asked from the database; here it is open
        var row = new Dictionary<string, object?> { ["id"] = 1, ["status"] = status, ["risk-level"] = risk, ["isImplementer"] = true };

        RecordReadColumns.FillComputed([row], computed, new Dictionary<string, object?> { ["roles"] = new[] { role } }, [], new DateTime(2026, 12, 30), "en");

        Assert.Equal((decides, closes), ((bool)row["canApproveOrReject"]!, (bool)row["canClose"]!));
    }

    /// <summary>A change of a high risk records its implementation too, and only the two who approve it may close it.</summary>
    [Fact]
    public void A_change_of_a_high_risk_is_implemented_and_then_closed_by_who_approves_it()
    {
        var steps = Model()["workflows"]!.AsObject().Single().Value!["payload"]!["transitions"]!.AsArray();
        JsonNode Step(string slug) => steps.Single(t => (string?)t!["slug"] == slug)!;
        string[] From(string slug) => [.. Step(slug)["from"]!.AsArray().Select(s => (string)s!)];

        Assert.Contains("senior-approved", From("implement"));
        Assert.Equal("implementer", (string?)Step("implement")["gate"]);
        Assert.Contains("pending-closure", From("close-high"));
        Assert.Equal(["SystemAdmin", "EngineeringManager"], Step("close-high")["roles"]!.AsArray().Select(r => (string)r!));
        Assert.Equal(("record['risk-level'] != 'high'", "record['risk-level'] == 'high'"), ((string?)Step("close")["condition"], (string?)Step("close-high")["condition"]));
    }

    [Theory]
    [InlineData("moc-record-implementation")]
    [InlineData("moc-mark-documents-updated")]
    [InlineData("moc-mark-training-completed")]
    public void The_steps_before_closing_are_for_the_roles_of_the_menu(string action)
    {
        var steps = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();
        Assert.Contains(steps, s => (string?)(s!["gate"] ?? s["parameters"]?["gate"]) == "implementer");
        Assert.Equal(Model()["menu"]!["roles"]!.ToJsonString(), Model()["access"]!["gates"]!["implementer"]!["roles"]!.ToJsonString());
    }

    [Fact]
    public void An_update_refuses_a_field_its_action_names_as_required_even_when_the_field_is_not_sent()
    {
        var type = ModelRecords.Parse("desk", "note", """
            { "fields": [ { "slug": "text", "type": "text", "maxLength": 50, "title": { "fa": "متن", "en": "Text" } },
                          { "slug": "other", "type": "text", "required": true, "maxLength": 50, "title": { "fa": "دیگر", "en": "Other" } } ] }
            """);
        var named = new JsonObject { ["map"] = new JsonObject { ["text"] = "text" }, ["required"] = new JsonArray("text") };
        var nothingSent = new Dictionary<string, object?>();
        Assert.NotNull(RecordWrites.CheckRequired(type, named, nothingSent, onlyMapped: true));   // named by the action: must be given
        Assert.NotNull(RecordWrites.CheckRequired(type, named, new Dictionary<string, object?> { ["text"] = "" }, onlyMapped: true));
        Assert.Null(RecordWrites.CheckRequired(type, named, new Dictionary<string, object?> { ["text"] = "done" }, onlyMapped: true));
        Assert.Null(RecordWrites.CheckRequired(type, new JsonObject(), nothingSent, onlyMapped: true));   // a required field of the record is checked only when it changes
    }

    [Fact]
    public void The_detail_page_has_a_valid_key_and_is_the_page_the_model_names()
    {
        var model = Model();
        Assert.Equal("/p/moc.change-details?id={id}", (string?)model["detail"]!["page"]);
        Assert.NotNull(model["detail"]!["moc.change-details"]);
    }
}
