using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1132, SCRUM-1133: the review of what the AI proposed for a document: the right on a classification, what a decision takes over, the stages, and the figures of the page. No database.
/// </summary>
public sealed class DocumentIntelligenceShippedTests
{
    private static readonly string[] Stages = ["Uploaded", "AIProcessing", "Classified", "DisciplineAssigned", "UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase"];

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);

    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);

    private static JsonObject[] Steps(string action) => Action(action)["parameters"]!["steps"]!.AsArray().Select(s => s!.AsObject()).ToArray();

    /// <summary>The model of the AI module keeps its own readers; each part of the review names the right it reads or writes a classification under.</summary>
    [Fact]
    public void Each_part_names_its_right_on_the_classifications()
    {
        Assert.DoesNotContain("EngineeringDocuments", ShippedDefinitions.ContainerPayload("model", "ai.classification")["access"]!.ToJsonString());
        foreach (var source in new[] { "eng-intel-count-classifications", "eng-intel-review-classifications" })
            Assert.Equal("EngineeringDocuments.View", (string?)Source(source)["parameters"]!["permission"]);
        foreach (var action in new[] { "eng-intel-approve-classification", "eng-intel-reject-classification" })
            Assert.All(Steps(action).Where(s => (string?)s["parameters"]!["model"] == "ai.classification"), s => Assert.Equal((string?)Action(action)["permission"], (string?)s["parameters"]!["permission"]));
    }

    /// <summary>The review moves the stage of the AI review. The status of the document is moved by its flow alone.</summary>
    [Theory]
    [InlineData("eng-intel-advance-stage")]
    [InlineData("eng-intel-approve-classification")]
    public void The_review_never_writes_the_status_of_the_document(string action)
    {
        var fields = Steps(action).Where(s => (string?)s["parameters"]!["model"] == "documents.item" && s["parameters"]!["map"] is not null)
            .SelectMany(s => s["parameters"]!["map"]!.AsObject().Select(m => (string)m.Value!)).ToArray();
        Assert.Contains("ai-stage", fields);
        Assert.DoesNotContain("status", fields);
        Assert.DoesNotContain(Steps(action), s => (string?)s["handler"] == "workflow.transition");
    }

    [Fact]
    public void Only_a_known_stage_is_accepted()
    {
        var deny = PEMS.Application.Expressions.ExpressionCompiler.Compile((string)Assert.Single(Steps("eng-intel-advance-stage"))["parameters"]!["deny"]![0]!["when"]!);
        bool Refused(string? stage) => deny.EvaluateCondition(new(new Dictionary<string, object?>
        {
            ["row"] = new Dictionary<string, object?>(), ["values"] = new Dictionary<string, object?> { ["newStage"] = stage }, ["user"] = new Dictionary<string, object?>(),
        }, DateTime.Today));

        Assert.All(Stages, s => Assert.False(Refused(s)));
        Assert.All(new[] { "Archived", "", null }, s => Assert.True(Refused(s)));
    }

    /// <summary>Only what the reviewer ticked and the AI proposed is taken over; everything else keeps the value of the document.</summary>
    [Fact]
    public async Task An_approved_classification_takes_over_the_ticked_proposals()
    {
        async Task<IReadOnlyDictionary<string, string?>> Taken(params (string Name, string? Value)[] given)
        {
            var step = Steps("eng-intel-approve-classification").Single(s => (string?)s["as"] == "v");
            var values = step["values"]!.AsObject().ToDictionary(v => v.Key, v => (string?)null);
            foreach (var (name, value) in new (string, string?)[] { ("oldDiscipline", "3"), ("oldMr", "9"), ("oldRevision", "01"), ("oldPurpose", "IFR"), ("oldType", "GEN") }.Concat(given)) values[name] = value;
            var outcome = await new ValuesComputeStep(null).ExecuteAsync(new ActionInvocation(values, "en", [], "tester", (JsonObject)step["parameters"]!.DeepClone()), default);
            Assert.True(outcome.Ok);
            return outcome.Returned!;
        }
        async Task<bool> Refused(params (string Name, string? Value)[] given)
        {
            var step = Steps("eng-intel-approve-classification").Single(s => (string?)s["as"] == "v");
            var values = step["values"]!.AsObject().ToDictionary(v => v.Key, v => given.FirstOrDefault(g => g.Name == v.Key).Value);
            foreach (var (name, value) in given) values[name] = value;
            return !(await new ValuesComputeStep(null).ExecuteAsync(new ActionInvocation(values, "en", [], "tester", (JsonObject)step["parameters"]!.DeepClone()), default)).Ok;
        }
        // a ticked proposal that no record has is not said to be applied
        Assert.True(await Refused(("applyDiscipline", "true"), ("disciplineCode", "XX")));
        Assert.True(await Refused(("applyMR", "true"), ("mrNumber", "MR-1")));
        Assert.False(await Refused(("disciplineCode", "XX"), ("mrNumber", "MR-1")));   // not ticked
        Assert.False(await Refused(("applyDiscipline", "true"), ("disciplineCode", "XX"), ("byName", "5"), ("applyMR", "true"), ("mrNumber", "MR-1"), ("foundMr", "8")));

        static string Line(IReadOnlyDictionary<string, string?> r) => string.Join("|", new[] { "discipline", "mr", "revision", "purpose", "type" }.Select(k => r[k]));

        Assert.Equal("3|9|01|IFR|GEN", Line(await Taken()));
        Assert.Equal("3|9|01|IFR|GEN", Line(await Taken(("newRevision", "02"), ("newPurpose", "IFC"))));   // proposed, not ticked
        Assert.Equal("5|8|02|IFC|DWG", Line(await Taken(("byName", "5"), ("foundMr", "8"), ("applyRevision", "true"), ("newRevision", "02"), ("applyIssuePurpose", "true"), ("newPurpose", "IFC"), ("newType", "DWG"))));
        Assert.Equal("4|9|01|IFR|GEN", Line(await Taken(("byCode", "4"), ("byName", "5"), ("applyRevision", "true"), ("newRevision", " "))));   // the code goes before the name; a blank proposal changes nothing
    }

    [Fact]
    public void The_figures_of_the_page_are_worked_out_from_the_counts()
    {
        var documents = ShippedRows.Row([("total", 12), .. Stages.Select((s, i) => (s, (object?)i))]);
        var rows = new ShippedRows(DateTime.Now, new()
        {
            ["eng-intel-documents"] = [documents], ["eng-intel-count-classifications"] = [ShippedRows.Row(("pendingClassification", 3))],
            ["eng-intel-count-tags"] = [ShippedRows.Row(("pendingTags", 4))], ["eng-intel-count-comments"] = [ShippedRows.Row(("openComments", 5))],
        });

        var counts = Assert.Single(rows.Read("eng-intel-counts"));
        Assert.Equal("12|3|4|5", string.Join("|", new[] { "total", "pendingClassification", "pendingTags", "openComments" }.Select(k => counts[k])));
        Assert.Equal(Stages.Select((s, i) => $"{s}:{i}"), rows.Read("eng-intel-stages").Select(r => $"{r["id"]}:{r["count"]}"));
    }

    [Fact]
    public void The_opened_document_shows_its_present_stage()
    {
        var rows = new ShippedRows(DateTime.Now, new() { ["eng-intel-review-head"] = [ShippedRows.Row(("id", 1), ("stageKey", "Revision"))] }).Read("eng-intel-review-stages", ("id", "1"));
        Assert.Equal(["UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase"], rows.Select(r => (string)r["id"]!));
        Assert.Equal("Revision", (string)Assert.Single(rows, r => r["current"] is true)["id"]!);
    }
}
