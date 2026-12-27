using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1133: the life of an engineering document is the flow of its model, in place of the deleted document workflow service: its steps, who may take them, the refusals, the letters and the history.
/// Spec tests over the shipped definitions. No database.
/// </summary>
public sealed class EngineeringDocumentFlowShippedTests
{
    private static readonly string[] WorkflowActions =
        ["eng-doc-submit", "eng-doc-check", "eng-doc-idc-respond", "eng-doc-approve", "eng-doc-reject", "eng-doc-revise-resubmit", "eng-doc-issue", "eng-doc-client-response", "document-check", "document-approve", "document-reject"];

    private static JsonObject Flow => ShippedDefinitions.Load("workflow", "documents.item")["payload"]!.AsObject();

    private static Dictionary<string, JsonObject> Transitions => Flow["transitions"]!.AsArray().ToDictionary(t => (string)t!["slug"]!, t => t!.AsObject());

    private static JsonObject Model => ShippedDefinitions.ContainerPayload("model", "documents.item");

    private static JsonObject[] Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray().Select(s => s!.AsObject()).ToArray();

    private static JsonObject Move(string action) => Steps(action).Single(s => (string?)s["handler"] == "workflow.transition");

    private static string[] Texts(JsonNode? list) => list?.AsArray().Select(v => (string)v!).ToArray() ?? [];

    [Fact]
    public void The_flow_passes_the_definition_check_and_parses()
    {
        Assert.Empty(SlugWorkflowShape.Validate(Flow).Select(e => e.Pointer + " " + e.Message));
        Assert.NotNull(ModelFlow.Parse("documents.item", Flow.ToJsonString()));
    }

    [Theory]
    [InlineData("submit", "draft, rejected, revise > submitted")]
    [InlineData("check", "submitted > idc-review")]
    [InlineData("idc-approve", "idc-review > checked")]
    [InlineData("idc-reject", "idc-review > checked")]   // the answer of a discipline never rejects the document
    [InlineData("approve", "checked > approved")]
    [InlineData("reject-check", "submitted > rejected")]
    [InlineData("reject-final", "checked > rejected")]
    [InlineData("revise-check", "submitted > revise")]
    [InlineData("revise-final", "checked > revise")]
    [InlineData("issue", "approved > issued")]
    [InlineData("client-approve", "issued > client-approved")]
    [InlineData("client-return", "issued > rejected")]
    public void The_steps_are_those_of_the_deleted_service(string slug, string step)
    {
        Assert.Equal(12, Transitions.Count);
        Assert.Equal(step, string.Join(", ", Texts(Transitions[slug]["from"])) + " > " + (string)Transitions[slug]["to"]!);
    }

    [Theory]
    [InlineData("check", "SystemAdmin,EngineeringManager,EngineeringSupervisor")]
    [InlineData("reject-check", "SystemAdmin,EngineeringManager,EngineeringSupervisor")]
    [InlineData("revise-check", "SystemAdmin,EngineeringManager,EngineeringSupervisor")]
    [InlineData("approve", "SystemAdmin,EngineeringManager")]
    [InlineData("reject-final", "SystemAdmin,EngineeringManager")]
    [InlineData("revise-final", "SystemAdmin,EngineeringManager")]
    [InlineData("issue", "SystemAdmin,EngineeringManager,DocumentController")]
    public void A_step_is_taken_by_the_roles_of_its_old_stage(string slug, string roles)
        => Assert.Equal(roles.Split(','), Texts(Transitions[slug]["roles"]));

    /// <summary>The approval asks the right, and the own discipline of who may not approve all of them; the answer of the client asks its own right.</summary>
    [Fact]
    public void The_approval_and_the_answer_of_the_client_pass_their_gates()
    {
        var gates = Model["access"]!["gates"]!;
        Assert.Equal("approve", (string?)Transitions["approve"]["gate"]);
        Assert.Equal("EngineeringDocuments.Approve", (string?)gates["approve"]!["permission"]);
        Assert.Equal(["approveAll", "approveOwn"], Texts(gates["approve"]!["anyOf"]));
        Assert.Equal("EngineeringDocuments.ApproveAllDisciplines", (string?)gates["approveAll"]!["permission"]);
        Assert.Equal("""[{"discipline":"$userDisciplines"},{"discipline":null}]""", gates["approveOwn"]!["where"]!["$or"]!.ToJsonString());
        foreach (var slug in new[] { "client-approve", "client-return" }) Assert.Equal("client-response", (string?)Transitions[slug]["gate"]);
        Assert.Equal("Document.RecordClientResponse", (string?)gates["client-response"]!["permission"]);
    }

    [Theory]
    [InlineData("eng-doc-approve")]
    [InlineData("document-approve")]
    public void Who_wrote_the_document_does_not_approve_it(string action)
    {
        Assert.Equal("EngineeringDocuments.Approve", (string?)ShippedDefinitions.Payload("action", action)["permission"]);
        var first = Steps(action)[0];
        Assert.Equal("access.check", (string?)first["handler"]);
        Assert.Equal("""{"resource":"EngineeringDocuments","action":"Approve","mode":"sod"}""", first["parameters"]!.ToJsonString());
        Assert.Equal("field:id", (string?)first["values"]!["resourceId"]);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("issue")]
    public void A_document_on_hold_is_neither_approved_nor_issued(string slug)
        => Assert.Equal("values['on-hold'] == true", (string?)Assert.Single(Transitions[slug]["guards"]!.AsArray())!["when"]);

    [Theory]
    [InlineData("eng-doc-submit", "Draft|Rejected|Revise & Resubmit")]
    [InlineData("eng-doc-check", "Submitted")]
    [InlineData("document-check", "Submitted")]
    [InlineData("eng-doc-idc-respond", "IDC Review")]
    [InlineData("eng-doc-approve", "Checked")]
    [InlineData("document-approve", "Checked")]
    [InlineData("eng-doc-issue", "Approved")]
    [InlineData("eng-doc-client-response", "Issued")]
    public void A_document_in_another_status_is_refused(string action, string allowed)
    {
        var deny = (string)Assert.Single(Move(action)["parameters"]!["deny"]!.AsArray())!["when"]!;
        var statuses = new[] { "Draft", "Submitted", "IDC Review", "Checked", "Approved", "Issued", "Rejected", "Revise & Resubmit", "Client Approved", "Archived", "Superseded" };

        Assert.Equal(allowed.Split('|'), statuses.Where(s => !Holds(deny, s)));
    }

    private static bool Holds(string expression, string status)
        => PEMS.Application.Expressions.ExpressionCompiler.Compile(expression).EvaluateCondition(new(new Dictionary<string, object?>
        {
            ["row"] = new Dictionary<string, object?> { ["status"] = status }, ["values"] = new Dictionary<string, object?>(), ["user"] = new Dictionary<string, object?>(),
        }, DateTime.Today));

    /// <summary>Each asked discipline answers once, each answer is kept, and the document goes on when all answered; without a discipline the stage is skipped.</summary>
    [Fact]
    public void The_disciplines_vote_one_by_one()
    {
        var vote = Flow["statuses"]!.AsArray().Single(s => (string?)s!["slug"] == "idc-review")!["vote"]!;

        Assert.Equal("review-disciplines", (string?)vote["participants"]!["each"]);
        Assert.Equal("DisciplineId", (string?)vote["participants"]!["voters"]!["match"]);
        Assert.Equal(("all", "idc-approve", "idc-reject", "approve", true), ((string?)vote["strategy"], (string?)vote["approve"], (string?)vote["reject"], (string?)vote["empty"], (bool)vote["eachVote"]!));
        foreach (var slug in new[] { "idc-approve", "idc-reject" })
        {
            var effect = Assert.Single(Transitions[slug]["effects"]!.AsArray())!;
            Assert.Equal("documents.idc-referral", (string?)effect["model"]);
            Assert.Equal("""{"document":"id","discipline":"param:discipline"}""", effect["match"]!.ToJsonString());   // only the line of the own discipline
        }
        var asked = Steps("eng-doc-idc-respond").Single(s => (string?)s["handler"] == "record.read");
        Assert.Equal("step:v.discipline", (string?)asked["values"]!["discipline"]);
        Assert.Contains("user.discipline", Steps("eng-doc-idc-respond")[0].ToJsonString());   // never a discipline that was posted
    }

    [Theory]
    [InlineData("reject-check", "Check")]
    [InlineData("reject-final", "Approval")]
    [InlineData("revise-check", "Revise & Resubmit")]
    [InlineData("revise-final", "Revise & Resubmit")]
    public void A_return_clears_who_checked_and_approved_and_writes_the_internal_letter(string slug, string stage)
    {
        var effects = Transitions[slug]["effects"]!.AsArray().Select(e => e!.AsObject()).ToArray();

        Assert.Equal(["checked-by", "checked-date", "checked-by-name", "approved-by", "approved-date", "approved-by-name"],
            effects.Where(e => (string?)e["kind"] == "set-field" && !e.ContainsKey("value")).Select(e => (string)e["field"]!));
        var letter = effects.Single(e => (string?)e["kind"] == "create-record");
        Assert.Equal(("correspondence.letter", "related-document", "'Internal'", "'High'"),
            ((string?)letter["model"], (string?)letter["field"], (string?)letter["values"]!["letter-type"], (string?)letter["values"]!["priority"]));
        Assert.StartsWith("fillTokens(step.texts.subject,", (string)letter["values"]!["subject"]!);
        Assert.Contains(stage, (string)letter["texts"]!["subject"]!["en"]!);
    }

    [Fact]
    public void An_issue_makes_a_letter_only_when_the_delivery_needs_one()
    {
        var steps = Steps("eng-doc-issue");
        var made = steps.Where(s => (string?)s["handler"] == "record.create").ToArray();

        Assert.Equal(["correspondence.letter", "correspondence.letter-recipient"], made.Select(s => (string)s["parameters"]!["recordType"]!));
        Assert.All(made, s => Assert.StartsWith("steps.v.letter == 'yes'", (string)s["when"]!));
        Assert.Equal(3, steps[0]["parameters"]!["refuse"]!.AsArray().Count);   // the unit, the receiver and subject, the department
        Assert.True(Array.IndexOf(steps, steps.Single(s => (string?)s["handler"] == "workflow.transition")) < Array.IndexOf(steps, made[0]));   // no letter for a refused issue
    }

    [Fact]
    public void The_answer_of_the_client_needs_an_incoming_letter_of_this_document_or_of_none()
    {
        var steps = Steps("eng-doc-client-response");
        Assert.Equal("Document.RecordClientResponse", (string?)ShippedDefinitions.Payload("action", "eng-doc-client-response")["permission"]);
        var refusals = steps.Single(s => s["parameters"]?["refuse"] is not null)["parameters"]!["refuse"]!.AsArray().Select(r => (string)r!["when"]!).ToArray();
        Assert.Equal(["values.type != 'Incoming'", "not isEmpty(values.of) and text(values.of) != text(values.id)", "not (upper(trim(values.code)) in ['A', 'B', 'C', 'D'])"], refusals);
        foreach (var slug in new[] { "client-approve", "client-return" })
        {
            var revision = Transitions[slug]["effects"]!.AsArray().Single(e => (string?)e!["model"] == "documents.revision")!;
            Assert.Equal("""{"document":"id"}""", revision["match"]!.ToJsonString());   // a revision of this document only: the newest
            Assert.Equal("""{"order":"created-at","desc":true}""", revision["first"]!.ToJsonString());
        }
    }

    [Fact]
    public void Every_step_is_accepted_by_the_handler_it_names()
    {
        var handlers = ShippedKinds.ActionHandlers().GroupBy(h => h.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var action in WorkflowActions)
        {
            Assert.Empty(ShippedKinds.StepsHandler().ValidateParameters((JsonObject)ShippedDefinitions.Payload("action", action)["parameters"]!).Select(e => $"{action}{e.Pointer}: {e.Message}"));
            foreach (var step in Steps(action))
                Assert.Empty(handlers[(string)step["handler"]!].ValidateParameters(step["parameters"] as JsonObject).Select(e => $"{action}/{(string?)step["as"]}{e.Pointer}: {e.Message}"));
        }
    }

    // ---------------- what the reader sees ----------------

    [Theory]
    [InlineData("Draft", "current,upcoming,upcoming,upcoming,upcoming,upcoming")]
    [InlineData("IDC Review", "done,done,current,upcoming,upcoming,upcoming")]
    [InlineData("Issued", "done,done,done,done,done,current")]
    public void The_stages_show_where_the_document_is(string status, string states)
    {
        var rows = Rows(new() { ["eng-doc-status"] = [ShippedRows.Row(("id", 1), ("status", status))] }).Read("eng-doc-stages", ("id", "1"));
        Assert.Equal(states.Split(','), rows.Take(6).Select(r => (string)r["step"]!));
    }

    [Fact]
    public void A_document_the_reader_may_not_see_has_no_stages()
        => Assert.Empty(Rows(new() { ["eng-doc-status"] = [] }).Read("eng-doc-stages", ("id", "1")));

    /// <summary>The figures of the approvals: a document sent twice, rejected once and issued; the first end is the one of the first run. The answers of the disciplines count nowhere.</summary>
    [Fact]
    public void The_outcomes_count_the_runs_and_the_rejections()
    {
        Dictionary<string, object?> Step(int id, int record, string? transition, string? action = null) => ShippedRows.Row(("id", id), ("record", record), ("transition", transition), ("action", action));
        var rows = Rows(new() { ["eng-doc-outcomes-steps"] = [Step(5, 7, "issue"), Step(1, 7, "submit"), Step(2, 7, "reject-final"), Step(3, 7, "submit"), Step(6, 8, null, "Start"), Step(7, 8, null, "Issue")] }).Read("eng-doc-outcomes");

        Assert.Equal(["7|2|1|Rejected", "8|1|0|Completed"], rows.OrderBy(r => Convert.ToInt32(r["id"])).Select(r => $"{r["id"]}|{r["runs"]}|{r["rejected"]}|{r["firstStatus"]}"));
    }

    [Fact]
    public void The_queue_shows_what_waits_for_a_check_or_an_approval_until_a_status_is_chosen()
    {
        var where = ShippedDefinitions.Payload("data-source", "document-pending")["parameters"]!["where"]!.AsObject();
        Assert.Equal("""{"in":["Submitted","Checked"]}""", RecordWhereWhen.Apply(where, null)!["status"]!.ToJsonString());
        Assert.Equal("param:status", (string?)RecordWhereWhen.Apply(where, name => name == "status" ? "Approved" : null)!["status"]);
        Assert.Equal(["updated-at", "id"], Texts(ShippedDefinitions.Payload("data-source", "document-pending")["parameters"]!["sort"]));
    }

    /// <summary>The documents under way when the flow takes over: each old stage has its status, so no document loses its place.</summary>
    [Fact]
    public void The_running_documents_of_the_old_workflow_are_taken_over()
    {
        var legacy = Flow["legacy"]!;
        Assert.Equal(("EngineeringDocument", "Document"), ((string?)legacy["entity"], (string?)legacy["businessObjectType"]));
        Assert.Equal("""{"Check":"submitted","IDC":"idc-review","Approval":"checked","Issue":"approved"}""", legacy["stages"]!.ToJsonString());
        Assert.Equal(Flow["statuses"]!.AsArray().Select(s => (string)s!["slug"]!).Order(), legacy["values"]!.AsObject().Select(v => v.Key).Order());
    }

    private static ShippedRows Rows(Dictionary<string, List<Dictionary<string, object?>>> stored) => new(DateTime.Now, stored);
}
