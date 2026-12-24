using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the refusals of a flow step (<c>deny</c>: rules over row and user, each with its message), the two facts they need (<c>user.domain</c>, <c>user.steps</c>) and statuses of a flow that
/// share one stored value of an adopted table. Pure or in memory; synthetic slugs only (desk.job).
/// </summary>
public sealed class FlowStepRulesTests
{
    private const string Workflow = """
        { "slug": "job", "model": "job",
          "statuses": [
            { "slug": "planning", "title": { "en": "Planning", "fa": "برنامه‌ریزی" }, "initial": true },
            { "slug": "ready", "title": { "en": "Ready", "fa": "آماده" } },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "plan", "title": { "en": "Plan", "fa": "برنامه" }, "from": [ "planning" ], "to": "ready" },
            { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "ready" ], "to": "done",
              "deny": [
                { "when": "user.domain != 'Desk'", "message": { "en": "Only the desk finishes a job.", "fa": "فقط میز کار را تمام می‌کند." } },
                { "when": "row.team == null or user.discipline != row.team", "message": { "en": "Not your team.", "fa": "گروه شما نیست." } },
                { "when": "'plan' in user.steps", "message": { "en": "The planner does not finish.", "fa": "برنامه‌ریز پایان نمی‌دهد." } } ] } ] }
        """;

    private static readonly FlowTransition Finish = ModelFlow.Parse("desk.job", Workflow)!.Transitions.Single(t => t.Slug == "finish");
    private static Dictionary<string, object?> Row(int? team) => new() { ["id"] = 1, ["team"] = team };

    [Fact]
    public void The_first_rule_that_holds_refuses_with_its_own_message()
    {
        var user = new FlowUser("desk.agent", []) { Employee = 7, Discipline = 3, Domain = "Desk" };
        Assert.Null(Finish.Denied(Row(3), user));
        Assert.Equal("Only the desk finishes a job.", Finish.Denied(Row(3), user with { Domain = null })!.Texts["en"]);
        Assert.Equal("Not your team.", Finish.Denied(Row(4), user)!.Texts["en"]);
        Assert.Equal("Not your team.", Finish.Denied(Row(null), user)!.Texts["en"]);
        Assert.Equal("The planner does not finish.", Finish.Denied(Row(3), user with { Steps = ["plan"] })!.Texts["en"]);
        Assert.Null(Finish.Denied(Row(3), user with { Steps = ["other"] }));
        // My Work leaves a refused step out
        Assert.True(ModelInbox.Holds(Finish, Row(3), user));
        Assert.False(ModelInbox.Holds(Finish, Row(3), user with { Steps = ["plan"] }));
    }

    [Fact]
    public void A_role_named_in_override_passes_the_rule_and_the_step_knows_which_rule_it_passed()
    {
        var json = Workflow.Replace("\"when\": \"'plan' in user.steps\",", "\"when\": \"'plan' in user.steps\", \"override\": [ \"Desk.Lead\" ],");
        var step = ModelFlow.Parse("desk.job", json)!.Transitions.Single(t => t.Slug == "finish");
        var planner = new FlowUser("desk.agent", []) { Employee = 7, Discipline = 3, Domain = "Desk", Steps = ["plan"] };
        var lead = planner with { Roles = ["desk.lead"] };
        Assert.Equal("The planner does not finish.", step.Denied(Row(3), planner)!.Texts["en"]);
        Assert.Null(step.Overridden(Row(3), planner));
        Assert.Null(step.Denied(Row(3), lead));
        Assert.Equal("The planner does not finish.", step.Overridden(Row(3), lead)!.Texts["en"]);
        Assert.Null(step.Overridden(Row(3), lead with { Steps = [] }));                       // nothing passed, nothing logged
        Assert.Equal("Not your team.", step.Denied(Row(4), lead)!.Texts["en"]);               // the other rules bind the role too
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject()));
        Assert.Contains(SlugWorkflowShape.Validate(JsonNode.Parse(json.Replace("[ \"Desk.Lead\" ]", "\"Desk.Lead\""))!.AsObject()), e => e.Pointer == "/transitions/1/deny/2/override");
    }

    [Fact]
    public void A_step_may_ask_for_a_comment()
    {
        var json = Workflow.Replace("\"to\": \"ready\" }", "\"to\": \"ready\", \"comment\": \"required\" }");
        var flow = ModelFlow.Parse("desk.job", json)!;
        Assert.True(flow.Transitions.Single(t => t.Slug == "plan").CommentRequired);
        Assert.False(flow.Transitions.Single(t => t.Slug == "finish").CommentRequired);
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject()));
        Assert.Contains(SlugWorkflowShape.Validate(JsonNode.Parse(json.Replace("\"required\"", "\"yes\""))!.AsObject()), e => e.Pointer == "/transitions/0/comment");
    }

    [Fact]
    public void The_rules_of_a_step_read_the_row_and_the_user_only()
    {
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow)!.AsObject()));
        Assert.Contains(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow.Replace("'plan' in user.steps", "values.x == 1"))!.AsObject()), e => e.Pointer == "/transitions/1/deny");
        Assert.Contains(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow.Replace("\"when\": \"user.domain != 'Desk'\", ", ""))!.AsObject()), e => e.Pointer == "/transitions/1/deny/0/when");
    }

    [Fact]
    public void The_domain_and_the_steps_are_read_only_when_a_rule_names_them()
    {
        Assert.True(FlowUser.NeedsDomain("user.domain != 'Desk'"));
        Assert.False(FlowUser.NeedsDomain("row.domain == 'Desk'"));
        Assert.True(FlowUser.NeedsSteps("'plan' in user.steps"));
        Assert.True(FlowUser.Needs(Finish.Deny));
        Assert.False(FlowUser.Needs("row.steps > 1"));
        Assert.Equal(3, FlowUser.Whens(Finish.Deny).Count());
    }

    [Fact]
    public async Task The_domain_of_the_user_is_the_one_of_the_department_or_its_nearest_parent()
    {
        await using var db = PemsDbContextFactory.CreateInMemory(nameof(The_domain_of_the_user_is_the_one_of_the_department_or_its_nearest_parent));
        var parent = new Department { Name = "Desk", Code = "D1", OrganizationDomain = "Desk", IsActive = true };
        db.Departments.Add(parent);
        await db.SaveChangesAsync();
        var child = new Department { Name = "Front desk", Code = "D2", ParentDepartmentId = parent.DepartmentId, IsActive = true };
        db.Departments.Add(child);
        await db.SaveChangesAsync();
        db.Employees.Add(new Employee { EmployeeId = 41, FirstName = "Desk", LastName = "Agent", DepartmentId = child.DepartmentId, DisciplineId = 3, IsActive = true });
        db.Users.Add(new ApplicationUser { UserName = "desk.agent", Email = "desk.agent@pems.local", FullName = "Desk Agent", EmployeeId = 41 });
        await db.SaveChangesAsync();

        Assert.Equal("Desk", (await FlowUser.ForAsync(db, "desk.agent", [], ["user.domain == 'Desk'"], CancellationToken.None)).Domain);
        Assert.Null((await FlowUser.ForAsync(db, "desk.agent", [], ["user.employee != null"], CancellationToken.None)).Domain);   // not named, not read
        Assert.Null((await FlowUser.ForAsync(db, "nobody", [], ["user.domain == 'Desk'"], CancellationToken.None)).Domain);
    }

    private const string Job = """
        { "adopt": { "entity": "Job", "table": { "name": "Jobs", "key": "JobId" },
                     "columns": { "title": "Title", "stage": { "column": "Status", "values": { "planning": "Open", "ready": "Assigned", "released": "Assigned" } } },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "TYPE", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    [Fact]
    public void Statuses_of_a_flow_may_share_one_stored_value_and_the_open_task_tells_them_apart()
    {
        var kind = new ModelDefinitionKind(new EntityCatalog());
        Assert.Empty(kind.Validate(Job.Replace("TYPE", "status"), new DefinitionLimits()));
        Assert.Contains(kind.Validate(Job.Replace("\"type\": \"TYPE\"", "\"type\": \"text\", \"maxLength\": 40"), new DefinitionLimits()), e => e.Pointer.EndsWith("/values/released", StringComparison.Ordinal));

        var type = ModelRecords.Parse("tabqa", "job", Job.Replace("TYPE", "status"));
        Assert.Empty(ModelAdoptions.Register(type, new EntityCatalog(), new ModelBuilder().FinalizeModel()));
        var read = RecordSql.Column(type, "stage");
        Assert.Contains("WHEN N'Open' THEN N'planning' WHEN N'Assigned' THEN COALESCE((SELECT TOP (1) t.[s] FROM (SELECT ", read, StringComparison.Ordinal);
        Assert.Contains("[module] = N'tabqa' AND [model] = N'job' AND [closed-at] IS NULL AND [status] IN (N'ready', N'released')) t WHERE t.[r] = [JobId] ORDER BY t.[i] DESC), N'ready')", read, StringComparison.Ordinal);
        // both are written as the one value the readers of the table know
        Assert.Equal(("[Status]", (object?)"Assigned"), ModelAdoptions.WriteColumn(type, "stage", "released"));
        Assert.Equal(("[Status]", (object?)"Assigned"), ModelAdoptions.WriteColumn(type, "stage", "ready"));
    }
}
