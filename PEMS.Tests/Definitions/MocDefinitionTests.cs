using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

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
        var steps = Model()["actions"]!["moc-assess-risk"]!["payload"]!["parameters"]!["steps"]!.AsArray();
        Assert.Equal("record.update", (string?)steps[0]!["handler"]);
        Assert.Contains("risk-assessment-text", steps[0]!["parameters"]!["required"]!.AsArray().Select(n => (string?)n));
        Assert.Equal("workflow.transition", (string?)steps[1]!["handler"]);
        Assert.Equal("literal:assess", (string?)steps[1]!["values"]!["transition"]);
    }

    [Fact]
    public void The_detail_page_has_a_valid_key_and_is_the_page_the_model_names()
    {
        var model = Model();
        Assert.Equal("/p/moc.change-details?id={id}", (string?)model["detail"]!["page"]);
        Assert.NotNull(model["pages"]!["moc.change-details"]);
    }
}
