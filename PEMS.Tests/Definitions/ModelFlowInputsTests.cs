using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (E4, E5, E9, E12, T3): the generic flow inputs a converted module needs, pure or in memory: the one user root (<see cref="FlowUser"/>: name, roles, employee, discipline), a step kept
/// out of My Work (<c>"inbox": false</c>), a posted list of steps of which the first allowed is taken, the comment length, the strict cases of the entity cut-over, the help picture of a model
/// flow and the detail page a model names. Synthetic slugs only (desk.request).
/// </summary>
public sealed class ModelFlowInputsTests
{
    private const string Workflow = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "review", "title": { "en": "Review", "fa": "بازبینی" } },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "assess", "title": { "en": "Assess", "fa": "ارزیابی" }, "from": [ "draft" ], "to": "review", "inbox": false,
              "condition": "user.discipline != null and user.discipline == record.discipline" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "review" ], "to": "done", "roles": [ "Desk.Manager" ] } ] }
        """;

    private const string ModelPayload = """
        { "detailPage": "/p/desk-request-details?id={id}",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "discipline", "type": "number", "title": { "fa": "دیسیپلین", "en": "Discipline" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ],
          "search": { "fields": [ "title" ] } }
        """;

    private static readonly ModelFlow Flow = ModelFlow.Parse("desk.request", Workflow)!;
    private static readonly RecordType Type = ModelRecords.Parse("desk", "request", ModelPayload);

    private static InboxRow Row(int id, string stage, int discipline)
        => new(new Dictionary<string, object?> { ["id"] = id, ["title"] = "Request " + id, ["stage"] = stage, ["discipline"] = discipline }, id * 10, stage, DateTime.Now.AddHours(-1), null, false);

    [Fact]
    public void The_user_root_carries_the_employee_and_the_discipline_and_a_condition_reads_them()
    {
        var user = new FlowUser("desk.agent", ["Desk.Agent"]) { Employee = 7, Discipline = 3 };
        Assert.Equal(7, user.Root()["employee"]);
        Assert.Equal(3, user.Root()["discipline"]);
        var assess = Flow.Transitions.Single(t => t.Slug == "assess");
        Assert.True(ModelInbox.Holds(assess, Row(1, "draft", 3).Record, user));
        Assert.False(ModelInbox.Holds(assess, Row(1, "draft", 4).Record, user));
        // no employee read, or one with no discipline: the condition does not hold (no discipline is never a match)
        Assert.False(ModelInbox.Holds(assess, Row(1, "draft", 3).Record, ["Desk.Agent"], "desk.agent"));
        Assert.False(ModelInbox.Holds(assess, Row(1, "draft", 3).Record, user with { Discipline = null }));
    }

    [Fact]
    public void The_owner_list_of_a_status_reads_the_same_user_root()
    {
        var actors = new[] { new FlowResponsible("requester-manager", 1, null, null) { When = "user.employee == 7" }, new FlowResponsible("requester-manager", 2, null, null) };
        var row = new Dictionary<string, object?> { ["id"] = 1 };
        Assert.Equal(1, ModelFlowActors.Pick(actors, row, "desk.agent", [], new FlowUser("desk.agent", []) { Employee = 7 })!.Level);
        Assert.Equal(2, ModelFlowActors.Pick(actors, row, "desk.agent", [])!.Level);
    }

    [Fact]
    public void Only_an_expression_that_names_them_reads_the_employee_and_the_discipline()
    {
        Assert.True(FlowUser.Needs("user.discipline == record.discipline"));
        Assert.True(FlowUser.Needs("user.employee != null"));
        Assert.False(FlowUser.Needs("'Desk.Manager' in user.roles"));
        Assert.False(FlowUser.Needs((string?)null));
        Assert.True(FlowUser.Needs(JsonNode.Parse("""[ { "when": "user.discipline == null", "message": { "en": "No.", "fa": "خیر." } } ]""")));
        Assert.False(FlowUser.Needs(JsonNode.Parse("""[ { "when": "row.stage == 'done'", "message": { "en": "No.", "fa": "خیر." } } ]""")));
    }

    [Fact]
    public async Task The_user_is_read_with_the_employee_and_its_discipline_and_a_deny_rule_reads_them()
    {
        await using var db = PemsDbContextFactory.CreateInMemory(nameof(The_user_is_read_with_the_employee_and_its_discipline_and_a_deny_rule_reads_them));
        db.Employees.Add(new Employee { EmployeeId = 41, FirstName = "Desk", LastName = "Agent", DepartmentId = 1, DisciplineId = 3, IsActive = true });
        db.Users.Add(new ApplicationUser { UserName = "desk.agent", Email = "desk.agent@pems.local", FullName = "Desk Agent", EmployeeId = 41 });
        db.Users.Add(new ApplicationUser { UserName = "desk.guest", Email = "desk.guest@pems.local", FullName = "Desk Guest" });
        await db.SaveChangesAsync();

        var agent = await FlowUser.OfAsync(db, "desk.agent", ["Desk.Agent"], CancellationToken.None);
        Assert.Equal(((int?)41, (int?)3), (agent.Employee, agent.Discipline));
        var guest = await FlowUser.OfAsync(db, "desk.guest", [], CancellationToken.None);
        Assert.Equal(((int?)null, (int?)null), (guest.Employee, guest.Discipline));

        var deny = JsonNode.Parse("""[ { "when": "user.discipline == null or user.discipline != row.discipline", "message": { "en": "Not your discipline.", "fa": "دیسیپلین شما نیست." } } ]""");
        var values = new Dictionary<string, string?>();
        Assert.Null(await FlowUser.DeniedAsync(db, deny, new Dictionary<string, object?> { ["discipline"] = 3 }, values, "desk.agent", [], CancellationToken.None));
        Assert.Equal("Not your discipline.", (await FlowUser.DeniedAsync(db, deny, new Dictionary<string, object?> { ["discipline"] = 4 }, values, "desk.agent", [], CancellationToken.None))!.Texts["en"]);
        Assert.NotNull(await FlowUser.DeniedAsync(db, deny, new Dictionary<string, object?> { ["discipline"] = 3 }, values, "desk.guest", [], CancellationToken.None));
    }

    [Fact]
    public void A_step_marked_inbox_false_is_parsed_checked_and_never_makes_a_my_work_row()
    {
        Assert.False(Flow.Transitions.Single(t => t.Slug == "assess").Inbox);
        Assert.True(Flow.Transitions.Single(t => t.Slug == "approve").Inbox);
        Assert.DoesNotContain(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow)!.AsObject()), e => e.Pointer.Contains("inbox"));
        Assert.Contains(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow.Replace("\"inbox\": false", "\"inbox\": \"no\""))!.AsObject()), e => e.Pointer == "/transitions/0/inbox");

        var open = new HashSet<string> { "assess", "approve" };
        var user = new FlowUser("desk.agent", ["Desk.Manager"]) { Employee = 7, Discipline = 3 };
        var items = ModelInbox.Items(Type, Flow, [Row(1, "draft", 3), Row(2, "review", 3)], open, 7, (t, record) => ModelInbox.Holds(t, record, user), "Help desk", "میز خدمت", DateTime.Now);
        Assert.Equal(2, Assert.Single(items).BusinessObjectId);   // the draft's only step is out of the inbox, though the user may take it
    }

    [Fact]
    public void A_posted_list_names_its_steps_in_order_and_one_step_stays_one()
    {
        Assert.Equal(["approve"], ModelFlows.Listed(" approve "));
        Assert.Equal(["approve-low", "approve-high", "reject"], ModelFlows.Listed("approve-low, approve-high,,approve-low , reject"));
        Assert.Empty(ModelFlows.Listed(null));
        Assert.Empty(ModelFlows.Listed("  "));
        Assert.Equal(ModelFlows.MaxListed, ModelFlows.Listed(string.Join(",", Enumerable.Range(1, 40).Select(i => "s" + i))).Count);
        Assert.Equal(4000, ModelFlows.MaxComment);
    }

    [Fact]
    public void The_workflow_transition_action_checks_its_deny_rules()
    {
        var action = new WorkflowTransitionAction(null!);
        Assert.Empty(action.ValidateParameters(new JsonObject { ["recordType"] = "desk.request", ["deny"] = JsonNode.Parse("""[ { "when": "row.stage == 'done'", "message": { "en": "Closed.", "fa": "بسته است." } } ]""") }));
        Assert.Contains(action.ValidateParameters(new JsonObject { ["recordType"] = "desk.request", ["deny"] = JsonNode.Parse("""[ { "message": { "en": "Closed.", "fa": "بسته است." } } ]""") }),
            e => e.Pointer == "/deny/0/when");
    }

    private const string Cases = """
        { "entity": "DeskRequest", "businessObjectType": "DeskRequest",
          "cases": [
            { "value": "Review", "stage": "Approval", "open": [ "Desk.Admin", "Desk.Manager" ], "status": "review" },
            { "value": "Review", "stage": "Approval", "open": [ "Desk.Admin" ], "status": "review-admin-left" },
            { "value": "Draft", "stage": "Assessment", "open": [ "Discipline:*" ], "status": "draft" },
            { "value": "Done", "stage": null, "status": "done" },
            { "value": null, "status": "draft" } ] }
        """;

    private static readonly string[] CaseStatuses = ["draft", "review", "review-admin-left", "done"];

    [Fact]
    public void A_case_matches_on_the_stored_value_the_running_stage_and_the_open_lines_and_the_first_wins()
    {
        var legacy = EntityFlowCutover.Parse(JsonNode.Parse(Cases))!;
        Assert.Equal(5, legacy.Cases.Count);
        Assert.Equal("review", EntityFlowCutover.CaseOf(legacy, "Review", "Approval", ["Desk.Manager", "Desk.Admin"])!.Status);   // any order of the lines
        Assert.Equal("review-admin-left", EntityFlowCutover.CaseOf(legacy, "Review", "Approval", ["Desk.Admin"])!.Status);
        Assert.Null(EntityFlowCutover.CaseOf(legacy, "Review", "Approval", ["Desk.Manager"]));   // an unknown combination
        Assert.Null(EntityFlowCutover.CaseOf(legacy, "Review", null, []));
        Assert.Equal("draft", EntityFlowCutover.CaseOf(legacy, "Draft", "Assessment", ["Discipline:8"])!.Status);   // a prefix entry
        Assert.Null(EntityFlowCutover.CaseOf(legacy, "Draft", "Assessment", ["Discipline:8", "Discipline:9"]));   // one entry per line
        Assert.Equal("done", EntityFlowCutover.CaseOf(legacy, "Done", null, [])!.Status);   // stage null: no running instance
        Assert.Null(EntityFlowCutover.CaseOf(legacy, "Done", "Approval", ["Desk.Admin"]));
        Assert.Equal("draft", EntityFlowCutover.CaseOf(legacy, null, "Approval", ["Desk.Admin"])!.Status);   // value null: a stored NULL, any stage and lines
    }

    [Fact]
    public void Cases_are_checked_and_with_cases_the_values_map_is_not_demanded()
    {
        Assert.Empty(EntityFlowCutover.Check(JsonNode.Parse(Cases), CaseStatuses));
        var errors = EntityFlowCutover.Check(JsonNode.Parse(Cases.Replace("\"status\": \"done\"", "\"status\": \"closed\"").Replace("\"open\": [ \"Desk.Admin\" ]", "\"open\": \"Desk.Admin\"")), CaseStatuses);
        Assert.Contains(errors, e => e.Pointer == "/legacy/cases/3/status");
        Assert.Contains(errors, e => e.Pointer == "/legacy/cases/1/open");
        Assert.Contains(EntityFlowCutover.Check(JsonNode.Parse(Cases.Replace("\"businessObjectType\": \"DeskRequest\",", "")), CaseStatuses), e => e.Pointer == "/legacy/cases/0/stage");
        Assert.Contains(EntityFlowCutover.Check(JsonNode.Parse("""{ "entity": "DeskRequest", "cases": [ { "status": "draft", "colour": "red" } ] }"""), CaseStatuses), e => e.Pointer == "/legacy/cases/0/colour");
        Assert.Contains(EntityFlowCutover.Check(JsonNode.Parse("""{ "entity": "DeskRequest" }"""), CaseStatuses), e => e.Pointer == "/legacy/values");
    }

    [Fact]
    public void The_help_picture_of_a_model_flow_has_its_statuses_and_steps_in_the_language_asked()
    {
        var en = ModelFlowDiagram.Build(Flow, "Desk", "Requests", 3, "en");
        Assert.Equal(("WorkflowDiagram", "en", "Desk", "Requests", (int?)3), (en.VisualType, en.LanguageCode, en.SourceWorkflowModule, en.SourceWorkflowCategory, en.SourceWorkflowVersion));
        Assert.Equal(["draft", "review", "done"], en.Nodes.Select(n => n.Id));
        Assert.Equal("Review", en.Nodes[1].Label);
        var approve = Assert.Single(en.Edges, e => e.FromNodeId == "review");
        Assert.Equal(("done", "Approve", "terminal"), (approve.ToNodeId, approve.Label, approve.Kind));
        Assert.Equal("normal", Assert.Single(en.Edges, e => e.FromNodeId == "draft").Kind);
        var fa = ModelFlowDiagram.Build(Flow, "Desk", "Requests", 3, "fa");
        Assert.Equal("بازبینی", fa.Nodes[1].Label);
        Assert.Equal("تأیید", Assert.Single(fa.Edges, e => e.FromNodeId == "review").Label);
    }

    [Fact]
    public void A_model_names_its_detail_page_which_my_work_and_the_search_open()
    {
        Assert.Equal("/p/desk-request-details?id=12", Type.DetailOf(12));
        Assert.Equal("/p/desk-request-details?id={id}", Type.Search!.Url);
        Assert.Null(ModelRecords.Parse("desk", "request", ModelPayload.Replace("\"detailPage\": \"/p/desk-request-details?id={id}\",", "")).DetailOf(12));

        var item = Assert.Single(ModelInbox.Items(Type, Flow, [Row(12, "review", 3)], new HashSet<string> { "approve" }, 7, (_, _) => true, "Help desk", "میز خدمت", DateTime.Now));
        Assert.Equal("/p/desk-request-details?id=12", item.RecordPath);

        var kind = new ModelDefinitionKind();
        Assert.DoesNotContain(kind.Validate(ModelPayload, new DefinitionLimits()), e => e.Pointer == "/detailPage");
        Assert.Contains(kind.Validate(ModelPayload.Replace("?id={id}", ""), new DefinitionLimits()), e => e.Pointer == "/detailPage");
        Assert.Contains(kind.Validate(ModelPayload.Replace("/p/desk-request-details", "//elsewhere.example"), new DefinitionLimits()), e => e.Pointer == "/detailPage");
    }

    [Fact]
    public void The_detail_page_of_a_sectioned_model_is_its_detail_section_page()
    {
        Assert.Equal(("detail", "page"), DefinitionSections.Heads["model"]!["detailPage"]);
    }

    [Fact]
    public void A_carried_vote_status_gets_the_votes_of_the_old_lines_and_keeps_a_vote_already_given()
    {
        var when = new DateTime(2026, 12, 1, 10, 0, 0);
        var votes = EntityFlowCutover.Votes([
            new OldLine("Desk.Admin", null, "Approved", "Approve", when),
            new OldLine("Desk.Manager", null, "Pending", null, null),
            new OldLine(null, 42, "Rejected", null, when),
            new OldLine(null, null, "Pending", null, null) ]);   // a line of no role and no employee has no participant
        Assert.Equal(3, votes.Count);
        Assert.Equal(new CarriedVote("role:Desk.Admin", "Approve", when), votes[0]);
        Assert.Equal(new CarriedVote("role:Desk.Manager", "Pending", null), votes[1]);
        Assert.Equal(new CarriedVote("employee:42", "Reject", when), votes[2]);
        // the old outcome over the carried votes: all must approve, so the open one still decides
        var vote = new FlowVote("all", null, "approve", "reject", ["Desk.Admin", "Desk.Manager"], null, null);
        Assert.Null(ModelFlowActors.Next(vote, [new VoteSlot(1, "role:Desk.Admin", "Approve", null, when), new VoteSlot(2, "role:Desk.Manager", "Pending", null, null)]));
    }

    private const string Requested = """
        { "fields": [
            { "slug": "requested-by", "type": "lookup", "target": "entity:Employee", "targetLabel": "LastName", "default": "$employee", "title": { "en": "Requested by", "fa": "درخواست‌کننده" } },
            { "slug": "owner", "type": "number", "title": { "en": "Owner", "fa": "مالک" } },
            { "slug": "note", "type": "text", "maxLength": 50, "title": { "en": "Note", "fa": "یادداشت" } } ] }
        """;

    [Fact]
    public void The_employee_default_is_the_users_employee_on_a_number_or_lookup_field_and_read_only_when_asked()
    {
        var type = ModelRecords.Parse("desk", "request", Requested);
        var token = JsonValue.Create(RecordValues.EmployeeDefault);
        Assert.Equal(17, RecordValues.Default(type.Field("requested-by")!, token, "ali", 17));
        Assert.Equal(17, RecordValues.Default(type.Field("owner")!, token, "ali", 17));
        Assert.Null(RecordValues.Default(type.Field("requested-by")!, token, "ali", null));   // no employee: the field stays empty, as the old services stored it
        Assert.Equal("NotConvertible", RecordValues.Default(type.Field("note")!, token, "ali", 17)?.GetType().Name);   // a text field: the token does not fit (EntityJson is internal)
        Assert.Equal("x", RecordValues.Default(type.Field("note")!, JsonValue.Create("x"), "ali", 17));   // any other default as before
        Assert.True(RecordWrites.AsksEmployee(type, null));
        var plain = ModelRecords.Parse("desk", "request", Requested.Replace("\"default\": \"$employee\", ", ""));
        Assert.False(RecordWrites.AsksEmployee(plain, null));
        Assert.True(RecordWrites.AsksEmployee(plain, new JsonObject { ["defaults"] = new JsonObject { ["owner"] = RecordValues.EmployeeDefault } }));
    }
}
