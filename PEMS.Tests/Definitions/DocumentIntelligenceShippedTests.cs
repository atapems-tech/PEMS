using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1132, 1133: the review of what the AI proposed for a document is sources and actions over the models, in place of the deleted intelligence service: the rights of each decision, what a decision
/// writes, and the figures of the page. Spec tests over the shipped definitions. No database.
/// </summary>
public sealed class DocumentIntelligenceShippedTests
{
    private static readonly string[] Stages = ["Uploaded", "AIProcessing", "Classified", "DisciplineAssigned", "UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase"];

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);

    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);

    private static JsonObject[] Steps(string action) => Action(action)["parameters"]!["steps"]!.AsArray().Select(s => s!.AsObject()).ToArray();

    [Theory]
    [InlineData("eng-intel-approve-classification", "EngineeringDocuments.Approve")]
    [InlineData("eng-intel-approve-tag-link", "EngineeringDocuments.Approve")]
    [InlineData("eng-intel-advance-stage", "EngineeringDocuments.Approve")]
    [InlineData("eng-intel-reject-classification", "EngineeringDocuments.Create")]
    [InlineData("eng-intel-reject-tag-link", "EngineeringDocuments.Create")]
    public void Each_decision_asks_the_right_it_asked_before(string action, string permission)
    {
        Assert.Equal(permission, (string?)Action(action)["permission"]);
        Assert.DoesNotContain(Steps(action), s => (string?)s["handler"] == "operation.invoke");
    }

    [Theory]
    [InlineData("eng-intel-counts")]
    [InlineData("eng-intel-stages")]
    [InlineData("eng-intel-pending")]
    [InlineData("eng-intel-documents")]
    [InlineData("eng-intel-count-classifications")]
    [InlineData("eng-intel-count-tags")]
    [InlineData("eng-intel-count-comments")]
    [InlineData("eng-intel-review-head")]
    [InlineData("eng-intel-review-stages")]
    [InlineData("eng-intel-review-classifications")]
    [InlineData("eng-intel-review-tags")]
    [InlineData("eng-intel-review-comments")]
    public void Every_read_asks_the_view_right_of_the_documents(string source)
        => Assert.Equal("EngineeringDocuments.View", (string?)Source(source)["permission"]);

    [Theory]
    [InlineData("eng-intel-review-classifications", "document")]
    [InlineData("eng-intel-review-tags", "document")]
    [InlineData("eng-intel-review-comments", "vdr-item")]
    [InlineData("eng-intel-review-head", "id")]
    public void A_list_of_the_review_holds_the_rows_of_the_opened_document_only(string source, string field)
        => Assert.Equal("param:id", (string?)Source(source)["parameters"]!["where"]![field]);

    /// <summary>The model of the AI module keeps its own readers; each part of the review names the right it reads or writes a classification under.</summary>
    [Fact]
    public void Each_part_names_its_right_on_the_classifications()
    {
        Assert.DoesNotContain("EngineeringDocuments", ShippedDefinitions.ContainerPayload("model", "ai.classification")["access"]!.ToJsonString());
        foreach (var source in new[] { "eng-intel-count-classifications", "eng-intel-review-classifications" })
            Assert.Equal("EngineeringDocuments.View", (string?)Source(source)["parameters"]!["permission"]);
        foreach (var action in new[] { "eng-intel-approve-classification", "eng-intel-reject-classification" })
            Assert.All(Steps(action).Where(s => (string?)s["parameters"]!["recordType"] == "ai.classification"), s => Assert.Equal((string?)Action(action)["permission"], (string?)s["parameters"]!["permission"]));
    }

    /// <summary>The review moves the stage of the AI review. The status of the document is moved by its flow alone.</summary>
    [Theory]
    [InlineData("eng-intel-advance-stage")]
    [InlineData("eng-intel-approve-classification")]
    public void The_review_never_writes_the_status_of_the_document(string action)
    {
        var fields = Steps(action).Where(s => (string?)s["parameters"]!["recordType"] == "documents.item" && s["parameters"]!["map"] is not null)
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
        static string Line(IReadOnlyDictionary<string, string?> r) => string.Join("|", new[] { "discipline", "mr", "revision", "purpose", "type" }.Select(k => r[k]));

        Assert.Equal("3|9|01|IFR|GEN", Line(await Taken()));
        Assert.Equal("3|9|01|IFR|GEN", Line(await Taken(("newRevision", "02"), ("newPurpose", "IFC"))));   // proposed, not ticked
        Assert.Equal("5|8|02|IFC|DWG", Line(await Taken(("byName", "5"), ("foundMr", "8"), ("applyRevision", "true"), ("newRevision", "02"), ("applyIssuePurpose", "true"), ("newPurpose", "IFC"), ("newType", "DWG"))));
        Assert.Equal("4|9|01|IFR|GEN", Line(await Taken(("byCode", "4"), ("byName", "5"), ("applyRevision", "true"), ("newRevision", " "))));   // the code goes before the name; a blank proposal changes nothing
    }

    [Theory]
    [InlineData("eng-intel-approve-classification", "Approved")]
    [InlineData("eng-intel-reject-classification", "Rejected")]
    public void A_decision_on_a_classification_keeps_who_took_it(string action, string status)
    {
        var last = Steps(action)[^1];
        Assert.Equal("ai.classification", (string?)last["parameters"]!["recordType"]);
        Assert.Equal(("literal:" + status, "context:userId"), ((string?)last["values"]!["status"], (string?)last["values"]!["by"]));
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
        Assert.True((bool)Source("eng-intel-documents")["parameters"]!["where"]!["is-active"]!);
    }

    [Fact]
    public void The_opened_document_shows_its_present_stage()
    {
        var rows = new ShippedRows(DateTime.Now, new() { ["eng-intel-review-head"] = [ShippedRows.Row(("id", 1), ("stageKey", "Revision"))] }).Read("eng-intel-review-stages", ("id", "1"));
        Assert.Equal(["UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase"], rows.Select(r => (string)r["id"]!));
        Assert.Equal("Revision", (string)Assert.Single(rows, r => r["current"] is true)["id"]!);
    }

    [Fact]
    public void Every_step_and_source_is_accepted_by_the_part_it_names()
    {
        var handlers = ShippedKinds.ActionHandlers().GroupBy(h => h.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var action in new[] { "eng-intel-approve-classification", "eng-intel-reject-classification", "eng-intel-approve-tag-link", "eng-intel-reject-tag-link", "eng-intel-advance-stage" })
        {
            Assert.Empty(ShippedKinds.StepsHandler().ValidateParameters((JsonObject)Action(action)["parameters"]!).Select(e => $"{action}{e.Pointer}: {e.Message}"));
            foreach (var step in Steps(action))
                Assert.Empty(handlers[(string)step["handler"]!].ValidateParameters(step["parameters"] as JsonObject).Select(e => $"{action}/{(string?)step["as"]}{e.Pointer}: {e.Message}"));
        }
        foreach (var source in new[] { "eng-intel-pending", "eng-intel-review-head", "eng-intel-review-classifications", "eng-intel-review-tags", "eng-intel-review-comments" })
            Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Source(source)["parameters"] as JsonObject).Select(e => $"{source}{e.Pointer}: {e.Message}"));
    }
}
