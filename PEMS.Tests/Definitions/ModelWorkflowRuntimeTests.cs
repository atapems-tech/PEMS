using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Workflow;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1264 (G1 of SCRUM-1250): the runtime of a model's redesign workflow, the pure parts: the workflow as the runtime reads it (initial status, the transitions that leave a status, retired
/// statuses and transitions), the rows of the detail screen's workflow, the derived data source, action and detail screen, and the old workflow documents left to the platform. Synthetic data only.
/// </summary>
public sealed class ModelWorkflowRuntimeTests
{
    private const string Workflow = """
        { "slug": "review", "model": "ticket",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" } },
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "old", "title": { "en": "Old", "fa": "قدیمی" }, "retired": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "open" ], "to": "closed", "roles": [ "Desk.Agent" ], "condition": "record.score > 2",
              "effects": [ { "kind": "set-field", "field": "closed-at", "value": "now" } ] },
            { "slug": "archive", "title": { "en": "Archive", "fa": "بایگانی" }, "from": [ "open" ], "to": "old" },
            { "slug": "drop", "title": { "en": "Drop", "fa": "کنار گذاشتن" }, "from": [ "open" ], "to": "closed", "retired": true },
            { "slug": "reopen", "title": { "en": "Reopen", "fa": "بازگشایی" }, "from": [ "closed" ], "to": "open" } ] }
        """;

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "score", "type": "number", "title": { "fa": "امتیاز", "en": "Score" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } },
            { "slug": "closed-at", "type": "datetime", "title": { "fa": "زمان بستن", "en": "Closed at" } } ] }
        """;

    private static ModelFlow Flow() => ModelFlow.Parse("desk.ticket", Workflow)!;

    [Fact]
    public void The_redesign_workflow_is_read_with_its_initial_status()
    {
        var flow = Flow();
        Assert.Equal(("desk.ticket", "review"), (flow.ModelKey, flow.Slug));
        Assert.Equal("open", flow.Initial!.Slug);
        Assert.Equal("open", flow.Current(null));                   // a record made before the workflow is in the initial status
        Assert.Equal("closed", flow.Current("closed"));
        Assert.Equal("باز", flow.Status("open")!.Title("fa"));
        Assert.Equal("draft", ModelFlow.Parse("desk.ticket", Workflow.Replace("\"initial\": true", "\"retired\": false"))!.Initial!.Slug);   // none marked: the first live status
    }

    [Theory]
    [InlineData("desk.ticket", """{ "module": "Desk", "context": "Review", "stages": [] }""")]   // the old workflow document stays with the platform
    [InlineData("desk.other", Workflow)]                                                           // a workflow names its own model
    [InlineData("ticket", Workflow)]                                                               // a record type key is no model
    [InlineData("desk.ticket", "not json")]
    public void Anything_else_is_no_model_workflow(string key, string payload) => Assert.Null(ModelFlow.Parse(key, payload));

    [Fact]
    public void Only_live_transitions_to_live_statuses_leave_a_status()
    {
        var flow = Flow();
        Assert.Equal(new[] { "close" }, flow.Leaving("open").Select(t => t.Slug));   // archive reaches a retired status, drop is retired
        Assert.Equal(new[] { "reopen" }, flow.Leaving("closed").Select(t => t.Slug));
        Assert.Null(flow.Leaving("closed", "close"));
        Assert.NotNull(flow.Leaving("open", "close"));
        Assert.Empty(flow.Leaving("draft"));
    }

    [Fact]
    public void The_workflow_drives_the_status_field_and_a_new_record_starts_in_the_initial_status()
    {
        var type = ModelRecords.Parse("desk", "ticket", ModelPayload);
        Assert.Equal("stage", ModelFlow.StatusField(type)!.Name);
        var row = new Dictionary<string, object?> { ["title"] = "Printer", ["stage"] = "closed" };
        ModelFlows.SetInitial(Flow(), type, row);
        Assert.Equal("open", row["stage"]);   // whatever was posted
        var two = ModelRecords.Parse("desk", "ticket", ModelPayload.Replace("\"slug\": \"title\", \"type\": \"text\"", "\"slug\": \"status\", \"type\": \"status\""));
        Assert.Equal("status", ModelFlow.StatusField(two)!.Name);   // the field named status wins
        Assert.Null(ModelFlow.StatusField(ModelRecords.Parse("desk", "ticket", """{ "fields": [ { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } } ] }""")));
    }

    [Fact]
    public void The_rows_give_the_status_the_offered_transitions_and_the_history()
    {
        var flow = Flow();
        var denied = new FlowCheck(false, true, PEMS.UI.Abstractions.TranslatableText.Of(("en", "Not yet."), ("fa", "هنوز نه.")));
        var hidden = new FlowCheck(false, false, null);
        var checks = new List<(FlowTransition Transition, FlowCheck Check)> { (flow.Leaving("open", "close")!, denied), (flow.Transitions.Single(t => t.Slug == "reopen"), hidden) };
        var history = new List<Dictionary<string, object?>>
        {
            new() { ["transition"] = "reopen", ["from-status"] = "closed", ["to-status"] = "open", ["comment"] = "again", ["created-by"] = "agent1", ["created-at"] = new DateTime(2026, 12, 1, 8, 0, 0) },
            new() { ["transition"] = null, ["from-status"] = null, ["to-status"] = "open", ["created-by"] = "agent1", ["created-at"] = new DateTime(2026, 11, 30, 8, 0, 0) },
        };
        var rows = ModelWorkflowProvider.Rows(flow, 7, "open", "en", null, checks, history, new Dictionary<string, string> { ["agent1"] = "Sample Agent" }).Cast<Dictionary<string, object?>>().ToList();

        var instance = rows.Single(r => (string?)r["part"] == "instance");
        Assert.Equal((7, "open", "Open"), ((int)instance["instanceId"]!, (string?)instance["status"], (string?)instance["stage"]));
        var stages = rows.Where(r => (string?)r["part"] == "stage").ToDictionary(r => (string)r["key"]!, r => (string?)r["state"]);
        Assert.Equal(new Dictionary<string, string?> { ["draft"] = "upcoming", ["open"] = "current", ["closed"] = "done" }, stages);   // a retired status the record never had is left out

        var action = Assert.Single(rows, r => (string?)r["part"] == "action");   // a transition the user's roles or rights do not allow is not offered
        Assert.Equal(("close", false, "Not yet.", "Closed", "success"), ((string?)action["actionType"], (bool)action["allowed"]!, (string?)action["deniedReason"], (string?)action["target"], (string?)action["tone"]));

        var entries = rows.Where(r => (string?)r["part"] == "history").ToList();
        Assert.Equal(("Reopen", "Closed → Open", "Sample Agent", "again"), ((string?)entries[0]["title"], (string?)entries[0]["detail"], (string?)entries[0]["actor"], (string?)entries[0]["comment"]));
        Assert.Equal("2026-12-01T08:00:00.0000000Z", (string?)entries[0]["when"]);
        Assert.Equal(("Started", "Open", "info"), ((string?)entries[1]["title"], (string?)entries[1]["detail"], (string?)entries[1]["tone"]));
        Assert.Equal("شروع شد", (string?)((Dictionary<string, object?>)ModelWorkflowProvider.Rows(flow, 7, "open", "fa", "history", [], history)[1])["title"]);
    }

    [Fact]
    public async Task A_model_with_a_workflow_gets_its_workflow_source_transition_action_and_buttons_on_the_detail_screen()
    {
        var model = new PublishedDefinition("model", "desk.ticket", "core", 2, ModelPayload, "h1", """{ "fa": "تیکت", "en": "Ticket" }""");
        var workflow = new PublishedDefinition("workflow", "desk.ticket", "core", 1, Workflow, "w1");
        var plain = new DerivedModelStore(new Store(model));
        var flowing = new DerivedModelStore(new Store(model, workflow));

        Assert.Null(await plain.GetPublishedAsync("data-source", "desk.ticket.workflow"));
        Assert.Null(await plain.GetPublishedAsync("action", "desk.ticket.transition"));
        Assert.Null(JsonNode.Parse((await plain.GetPublishedAsync("page", "desk.ticket._detail"))!.PayloadJson)!["args"]!["workflowUrl"]);

        var source = JsonNode.Parse((await flowing.GetPublishedAsync("data-source", "desk.ticket.workflow"))!.PayloadJson)!;
        Assert.Equal(("model-workflow", "desk.ticket.read"), ((string?)source["provider"], (string?)source["permission"]));
        Assert.Empty(new ModelWorkflowProvider(null!).ValidateParameters(source["parameters"]!.AsObject()));
        var action = JsonNode.Parse((await flowing.GetPublishedAsync("action", "desk.ticket.transition"))!.PayloadJson)!;
        Assert.Equal("workflow.transition", (string?)action["handler"]);
        Assert.Empty(new WorkflowTransitionAction(null!).ValidateParameters(action["parameters"]!.AsObject()));
        Assert.NotEmpty(new WorkflowTransitionAction(null!).ValidateParameters(JsonNode.Parse("""{ "recordType": "ticket" }""")!.AsObject()));
        var args = JsonNode.Parse((await flowing.GetPublishedAsync("page", "desk.ticket._detail"))!.PayloadJson)!["args"]!;
        Assert.Equal(("/d/desk.ticket.workflow?f.id={{params.id|url}}", "/a/desk.ticket.transition"), ((string?)args["workflowUrl"], (string?)args["workflowAction"]));

        var details = JsonNode.Parse(RegisteredDefinitions.Get("component", "entity-details")!.PayloadJson)!;   // the template has the optional workflow part
        Assert.NotNull(details["parameters"]!["workflowUrl"]);
        Assert.Contains(details["regions"]!["content"]!.AsArray(), i => (string?)i!["component"] == "def:entity-workflow");
    }

    [Fact]
    public async Task SCRUM_1250_derivedOff_transition_serves_no_derived_step_action_so_the_flow_moves_only_through_the_models_own_actions()
    {
        var off = new PublishedDefinition("model", "desk.ticket", "core", 2, ModelPayload.Replace("{ \"fields\": [", "{ \"derivedOff\": [\"transition\"], \"fields\": [", StringComparison.Ordinal), "h2",
            """{ "fa": "تیکت", "en": "Ticket" }""");
        var store = new DerivedModelStore(new Store(off, new PublishedDefinition("workflow", "desk.ticket", "core", 1, Workflow, "w1")));

        Assert.DoesNotContain(new ModelDefinitionKind().Validate(off.PayloadJson, new DefinitionLimits()), e => e.Pointer == "/derivedOff");
        Assert.Null(await store.GetPublishedAsync("action", "desk.ticket.transition"));
        Assert.NotNull(await store.GetPublishedAsync("data-source", "desk.ticket.workflow"));   // the statuses and history are still read
        var args = JsonNode.Parse((await store.GetPublishedAsync("page", "desk.ticket._detail"))!.PayloadJson)!["args"]!;
        Assert.NotNull(args["workflowUrl"]);
        Assert.Null(args["workflowAction"]);
    }

    [Fact]
    public void A_workflow_of_the_old_shape_is_no_definition_any_more_and_does_not_run()
    {
        const string old = """{ "module": "Desk", "context": "Review", "stages": [] }""";
        var kind = new WorkflowDefinitionKind();
        Assert.Empty(kind.Validate(Workflow, new DefinitionLimits()));   // the engine reads what the kind accepts
        Assert.Contains(kind.Validate(old, new DefinitionLimits()), e => e.Pointer == "/statuses" && e.Code == "required");
        Assert.True(kind.Runs("desk.ticket", Workflow));
        Assert.False(kind.Runs("desk-review", old));
        Assert.False(kind.Runs("desk-review", "not json"));
    }

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }
}
