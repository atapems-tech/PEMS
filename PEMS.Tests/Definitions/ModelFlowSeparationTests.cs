using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1287 (E1-B1 of SCRUM-1250): separation of duties in a model's flow, as the old engine has it (WorkflowRuntimeService.cs:364 and :383). The explicit rule is a transition's
/// <c>forbidInitiator</c>; the implicit rule refuses the initiator on every responsible status. Both compare employee ids with the stored initiator: the employee of the newest start row of the
/// history (the row with no transition, or a row of a <c>"start": true</c> transition; a carried-over legacy row never counts). The pure parts, plus the user-to-employee lookup on EF InMemory.
/// Synthetic slugs only.
/// </summary>
public sealed class ModelFlowSeparationTests
{
    private const string Workflow = """
        { "slug": "approval", "model": "ticket",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" } },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "approval" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "approved", "roles": [ "Desk.Approver" ], "forbidInitiator": true },
            { "slug": "send-back", "title": { "en": "Send back", "fa": "برگشت" }, "from": [ "approval" ], "to": "draft" },
            { "slug": "resubmit", "title": { "en": "Resubmit", "fa": "ارسال دوباره" }, "from": [ "draft" ], "to": "approval", "start": true } ] }
        """;

    private const string SeparationEn = "Separation of duties: the workflow initiator cannot take this action.";
    private const string SeparationFa = "تفکیک وظایف: آغازکننده‌ی گردش‌کار نمی‌تواند این اقدام را انجام دهد.";

    private static ModelFlow Flow(string json = Workflow) => ModelFlow.Parse("desk.ticket", json)!;
    private static FlowTransition Step(string slug, string json = Workflow) => Flow(json).Transitions.Single(t => t.Slug == slug);

    private static Dictionary<string, object?> Row(string? transition, object? employee, string by, bool? legacy = null, string? action = null)
        => new() { ["transition"] = transition, ["employee"] = employee, ["created-by"] = by, ["legacy"] = legacy, ["action"] = action };

    private static IReadOnlyList<DefinitionFieldError> Validate(string json) => SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject());

    [Fact]
    public void The_initiator_may_not_take_a_forbidInitiator_step()
    {
        Assert.True(ModelFlowActors.SeparationOfDuties(true, 5, 5));
        var refused = ModelFlowActors.Refusal(Step("approve"), new FlowParties(5, 5));
        Assert.NotNull(refused);
        Assert.Equal((false, true), (refused!.Allowed, refused.Offered));   // offered, not allowed
        Assert.Equal(SeparationEn, refused.Reason!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal(SeparationFa, refused.Reason!.Resolve(CultureInfo.GetCultureInfo("fa")));
    }

    [Fact]
    public void Another_employee_may()
    {
        Assert.False(ModelFlowActors.SeparationOfDuties(true, 6, 5));
        Assert.Null(ModelFlowActors.Refusal(Step("approve"), new FlowParties(6, 5)));
        Assert.False(ModelFlowActors.SeparationOfDuties(false, 5, 5));                       // a step without forbidInitiator on a role status is the initiator's too
        Assert.Null(ModelFlowActors.Refusal(Step("send-back"), new FlowParties(5, 5)));
    }

    [Fact]
    public async Task The_comparison_is_on_employee_ids_not_user_names()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-sod-" + Guid.NewGuid().ToString("N"));
        db.Users.AddRange(
            new ApplicationUser { UserName = "first.login", EmployeeId = 5, FullName = "Sample One" },
            new ApplicationUser { UserName = "second.login", EmployeeId = 5, FullName = "Sample One (second login)" },
            new ApplicationUser { UserName = "no.employee", FullName = "Sample Service" });
        await db.SaveChangesAsync();
        var initiator = ModelFlowActors.Initiator(Flow(), [Row(null, 5, "first.login")]);
        Assert.Equal(5, initiator);

        // two user names with one employee: refused
        var second = await ModelFlowActors.EmployeeOfAsync(db, "second.login", default);
        Assert.Equal(5, second);
        Assert.NotNull(ModelFlowActors.Refusal(Step("approve"), new FlowParties(second, initiator)));

        // the same user name re-linked to another employee: allowed
        db.Users.Single(u => u.UserName == "first.login").EmployeeId = 9;
        await db.SaveChangesAsync();
        var relinked = await ModelFlowActors.EmployeeOfAsync(db, "first.login", default);
        Assert.Equal(9, relinked);
        Assert.Null(ModelFlowActors.Refusal(Step("approve"), new FlowParties(relinked, initiator)));

        Assert.Null(await ModelFlowActors.EmployeeOfAsync(db, "no.employee", default));
        Assert.Null(await ModelFlowActors.EmployeeOfAsync(db, "unknown.login", default));
        Assert.Null(await ModelFlowActors.EmployeeOfAsync(db, null, default));
    }

    [Fact]
    public void An_actor_without_an_employee_is_not_checked()
    {
        Assert.False(ModelFlowActors.SeparationOfDuties(true, null, 5));
        Assert.Null(ModelFlowActors.Refusal(Step("approve"), new FlowParties(null, 5)));
    }

    [Fact]
    public void Who_started_it_is_known_without_an_employee_too()
    {
        var started = ModelFlowActors.Start(Flow(), [new Dictionary<string, object?> { ["transition"] = null, ["employee"] = null, ["created-by"] = "Sara" }]);
        Assert.NotNull(ModelFlowActors.Refusal(Step("approve"), new FlowParties(null, null).With(started, "sara")));
        Assert.Null(ModelFlowActors.Refusal(Step("approve"), new FlowParties(null, null).With(started, "reza")));
        Assert.Null(ModelFlowActors.Refusal(Step("approve"), new FlowParties(null, null).With(new(null, null), null)));   // nobody is not the same user as nobody
    }

    [Fact]
    public void A_flow_without_an_initiator_employee_is_not_checked()
    {
        Assert.False(ModelFlowActors.SeparationOfDuties(true, 5, null));
        Assert.Null(ModelFlowActors.Refusal(Step("approve"), new FlowParties(5, null)));
        Assert.Null(ModelFlowActors.Initiator(Flow(), []));                                   // an old row: no history
        Assert.Null(ModelFlowActors.Initiator(Flow(), [Row(null, null, "service.login")]));   // a start by a user with no employee
        Assert.False(ModelFlowActors.SeparationOfDuties(true, null, null));                   // null never equals null
    }

    [Fact]
    public void The_initiator_is_the_newest_start_row()
    {
        var flow = Flow();
        // newest first, as the history is read
        Assert.Equal(5, ModelFlowActors.Initiator(flow, [Row("send-back", 9, "approver"), Row("submit", 5, "requester"), Row(null, 5, "requester")]));   // non-start steps change nothing
        Assert.Equal(7, ModelFlowActors.Initiator(flow, [Row("resubmit", 7, "other"), Row("send-back", 9, "approver"), Row(null, 5, "requester")]));   // a start step makes its actor the initiator
        Assert.Null(ModelFlowActors.Initiator(flow, [Row("resubmit", null, "service"), Row(null, 5, "requester")]));                                // the newest start row counts, even without an employee
        Assert.True(ModelFlowActors.IsStartRow(flow, Row(null, 5, "requester")));
        Assert.True(ModelFlowActors.IsStartRow(flow, Row("resubmit", 5, "requester")));
        Assert.False(ModelFlowActors.IsStartRow(flow, Row("submit", 5, "requester")));
        Assert.Equal(5, ModelFlowActors.Initiator(flow, [Row(null, 5L, "requester")]));                                                            // the stored int may come back wider
    }

    [Fact]
    public void An_auto_skip_row_with_a_null_employee_does_not_change_the_initiator()
    {
        // ruling 2: a carried-over row that matches no transition keeps its old action name, with transition null and legacy true; it is never a start row
        var flow = Flow();
        var autoSkip = Row(null, null, "system", legacy: true, action: "AutoSkip");
        Assert.False(ModelFlowActors.IsStartRow(flow, autoSkip));
        Assert.Equal(5, ModelFlowActors.Initiator(flow, [autoSkip, Row(null, 5, "requester", legacy: false)]));
        Assert.Equal(5, ModelFlowActors.Initiator(flow, [Row(null, 8, "other", legacy: true, action: "Return"), Row(null, 5, "requester")]));
    }

    [Fact]
    public void The_initiator_may_not_act_on_a_responsible_status_even_without_forbidInitiator()
    {
        // the implicit rule of the old engine (WorkflowRuntimeService.cs:364): on a responsibility stage the initiator is refused whatever the transition says. B2 validates the responsible block.
        var json = Workflow.Replace("""{ "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" } }""",
            """{ "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" }, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } }""");
        Assert.True(Flow(json).Status("approval")!.Responsible);
        var sendBack = Step("send-back", json);
        Assert.True(sendBack.FromResponsible);
        var refused = ModelFlowActors.Refusal(sendBack, new FlowParties(5, 5));
        Assert.Equal((false, true), (refused!.Allowed, refused.Offered));
        Assert.Equal("Separation of duties: the workflow initiator cannot act on its approval stages.", refused.Reason!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("تفکیک وظایف: آغازکننده‌ی گردش‌کار نمی‌تواند روی مراحل تأیید آن اقدام کند.", refused.Reason!.Resolve(CultureInfo.GetCultureInfo("fa")));
        Assert.Null(ModelFlowActors.Refusal(sendBack, new FlowParties(6, 5)));     // anyone else
        Assert.Null(ModelFlowActors.Refusal(sendBack, new FlowParties(null, 5)));  // the no-employee rule of :362 comes with B2's candidates
        Assert.False(Step("submit", json).FromResponsible);                         // a role status is unchanged
        Assert.Null(ModelFlowActors.Refusal(Step("submit", json), new FlowParties(5, 5)));
    }

    [Fact]
    public void forbidInitiator_and_start_must_be_bools()
    {
        Assert.Empty(Validate(Workflow));
        var errors = Validate(Workflow.Replace("\"forbidInitiator\": true", "\"forbidInitiator\": \"yes\", \"start\": 1"));
        Assert.Contains(errors, e => e.Pointer == "/transitions/1/forbidInitiator");
        Assert.Contains(errors, e => e.Pointer == "/transitions/1/start");
        Assert.Equal(2, errors.Count);
        var first = Validate(Workflow.Replace("\"to\": \"approval\" },", "\"to\": \"approval\", \"forbidInitiator\": 0, \"start\": \"true\" },"));
        Assert.Contains(first, e => e.Pointer == "/transitions/0/forbidInitiator");
        Assert.Contains(first, e => e.Pointer == "/transitions/0/start");
    }

    [Fact]
    public void The_flow_root_takes_a_legacy_object_and_leaves_its_content_to_the_cut_over()
    {
        var withLegacy = Workflow.Replace("\"model\": \"ticket\",", "\"model\": \"ticket\", \"legacy\": { \"workflow\": \"desk-ticket-approval\", \"stages\": { \"approval\": \"approval\" } },");
        Assert.Empty(Validate(withLegacy));
        Assert.NotNull(Flow(withLegacy));
        Assert.Contains(Validate(Workflow.Replace("\"model\": \"ticket\",", "\"model\": \"ticket\", \"legacy\": \"desk-ticket-approval\",")), e => e.Pointer == "/legacy");
    }

    [Fact]
    public void The_detail_screen_shows_the_step_disabled_with_the_reason()
    {
        var flow = Flow();
        var approve = flow.Leaving("approval", "approve")!;
        var checks = new List<(FlowTransition Transition, FlowCheck Check)> { (approve, ModelFlowActors.Refusal(approve, new FlowParties(5, 5))!), (flow.Leaving("approval", "send-back")!, FlowCheck.Yes) };
        foreach (var (culture, reason) in new[] { ("en", SeparationEn), ("fa", SeparationFa) })
        {
            var actions = ModelWorkflowProvider.Rows(flow, 3, "approval", culture, "actions", checks, []).Cast<Dictionary<string, object?>>().ToList();
            Assert.Equal(2, actions.Count);
            Assert.Equal(("approve", false, reason), ((string?)actions[0]["actionType"], (bool)actions[0]["allowed"]!, (string?)actions[0]["deniedReason"]));
            Assert.Equal(("send-back", true, (string?)null), ((string?)actions[1]["actionType"], (bool)actions[1]["allowed"]!, (string?)actions[1]["deniedReason"]));
        }
    }

    [Fact]
    public void A_legacy_history_row_shows_its_old_action_name_not_a_start()
    {
        var flow = Flow();
        var history = new List<Dictionary<string, object?>>
        {
            new() { ["transition"] = null, ["legacy"] = true, ["action"] = "AutoSkip", ["from-status"] = "approval", ["to-status"] = "approved", ["comment"] = "auto-skip: not applicable", ["created-by"] = null },
            new() { ["transition"] = null, ["legacy"] = true, ["action"] = "Return", ["from-status"] = "approval", ["to-status"] = "draft", ["created-by"] = "approver" },
            new() { ["transition"] = null, ["from-status"] = null, ["to-status"] = "draft", ["created-by"] = "requester", ["employee"] = 5 },
        };
        var rows = ModelWorkflowProvider.Rows(flow, 3, "approved", "en", "history", [], history).Cast<Dictionary<string, object?>>().ToList();
        Assert.Equal(("AutoSkip", "Approval → Approved", "neutral"), ((string?)rows[0]["title"], (string?)rows[0]["detail"], (string?)rows[0]["tone"]));   // as the old history showed it
        Assert.Equal(("Returned", "Approval → Draft", "warning"), ((string?)rows[1]["title"], (string?)rows[1]["detail"], (string?)rows[1]["tone"]));
        Assert.Equal(("Started", "info"), ((string?)rows[2]["title"], (string?)rows[2]["tone"]));
        Assert.Equal("برگشت داده شد", (string?)((Dictionary<string, object?>)ModelWorkflowProvider.Rows(flow, 3, "approved", "fa", "history", [], history)[1])["title"]);
    }

    [Fact]
    public void An_act_of_its_own_shows_the_title_of_its_step()   // SCRUM-1499
    {
        var flow = Flow();
        var done = flow.Leaving("approval", "approve")!;
        flow = flow with { Transitions = [done with { Action = "Complete" }] };
        var history = new List<Dictionary<string, object?>> { new() { ["transition"] = "approve", ["action"] = "Complete", ["from-status"] = "approval", ["to-status"] = "approved" } };
        var row = ModelWorkflowProvider.Rows(flow, 3, "approved", "fa", "history", [], history).Cast<Dictionary<string, object?>>().Single();
        Assert.Equal((done.Title("fa"), "success"), ((string?)row["title"], (string?)row["tone"]));
    }

    [Fact]
    public void Record_types_and_flows_without_the_new_properties_are_unchanged()
    {
        // model unchanged: the old workflow document is no model flow and still validates; a flow without the new properties reads as before (no separation, no start step)
        const string old = """{ "module": "Desk", "context": "Review", "stages": [] }""";
        Assert.Null(ModelFlow.Parse("desk.ticket", old));
        Assert.False(SlugWorkflowShape.IsSlugShape(JsonNode.Parse(old)!.AsObject()));
        var plain = Flow(Workflow.Replace(", \"forbidInitiator\": true", "").Replace(", \"start\": true", ""));
        Assert.All(plain.Transitions, t => Assert.False(t.ForbidInitiator || t.Start || t.FromResponsible));
        Assert.All(plain.Statuses, s => Assert.False(s.Responsible));
        Assert.All(plain.Transitions, t => Assert.Null(ModelFlowActors.Refusal(t, new FlowParties(5, 5))));
        Assert.Equal(5, ModelFlowActors.Initiator(plain, [Row("resubmit", 7, "other"), Row(null, 5, "requester")]));   // without start: true a step never moves the initiator
    }

    // ---- SCRUM-1287 review fix 2: the runtime wiring. ModelFlows.CheckAsync is run itself, through a ServiceCollection, with explicit parties (as MoveAsync and the detail screen pass them),
    // so dropping the separation check from it, or checking other parties than the given ones, fails here. MoveAsync reads the record over SQL first; its refusal is the heavy test.

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private static IServiceProvider Services(PEMSDbContext db, string json = Workflow) => new ServiceCollection()
        .AddSingleton(db)
        .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("flow", "desk.ticket", "core", 1, json, "w1")))
        .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
        .BuildServiceProvider();

    private static Task<FlowCheck> CheckAsync(IServiceProvider services, string step, FlowParties? parties, string json = Workflow, IReadOnlyCollection<string>? roles = null, object? id = null)
        => ModelFlows.CheckAsync(services, ModelRecords.Parse("desk", "ticket", ModelPayload), Step(step, json),
            new Dictionary<string, object?> { ["id"] = id, ["title"] = "Printer", ["stage"] = "approval" }, roles ?? ["Desk.Approver"], "any.login", default, parties);

    private static string? En(FlowCheck check) => check.Reason?.Resolve(CultureInfo.GetCultureInfo("en"));

    [Theory]
    [InlineData("", "Desk.Approver", 6, true)]
    [InlineData("", "Desk.Other", 6, false)]                                                  // the role closes it
    [InlineData("", "Desk.Approver", 5, false)]                                               // so does the separation of duties
    [InlineData(", \"condition\": \"record.title == 'Other'\"", "Desk.Approver", 6, false)]   // and the condition
    public async Task CheckAsync_says_when_a_deny_rule_alone_closes_the_step(string condition, string role, int actor, bool byRule)   // SCRUM-1469
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-rule-" + Guid.NewGuid().ToString("N"));
        var json = Workflow.Replace("\"forbidInitiator\": true", "\"forbidInitiator\": true, \"deny\": [ { \"when\": \"row.title == 'Printer'\", \"message\": { \"en\": \"Not a printer.\", \"fa\": \"چاپگر نه.\" } } ]" + condition);

        var check = await CheckAsync(Services(db, json), "approve", new FlowParties(actor, 5), json, [role]);

        Assert.Equal((false, byRule), (check.Allowed, check.ByRule));
    }

    [Fact]
    public async Task CheckAsync_refuses_the_initiator_with_the_given_parties()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-sod-" + Guid.NewGuid().ToString("N"));
        var services = Services(db);

        var refused = await CheckAsync(services, "approve", new FlowParties(5, 5));
        Assert.Equal((false, true, SeparationEn), (refused.Allowed, refused.Offered, En(refused)));          // offered disabled, with the reason
        Assert.True((await CheckAsync(services, "approve", new FlowParties(6, 5))).Allowed);                  // another employee
        Assert.True((await CheckAsync(services, "approve", new FlowParties(null, 5))).Allowed);               // no actor employee: not checked (B2)
        Assert.True((await CheckAsync(services, "approve", new FlowParties(5, null))).Allowed);               // no initiator employee: not checked
        Assert.True((await CheckAsync(services, "send-back", new FlowParties(5, 5))).Allowed);               // no forbidInitiator, not a responsible status

        var noRole = await CheckAsync(services, "approve", new FlowParties(5, 5), roles: []);                // the role check comes first: not offered at all
        Assert.Equal((false, false), (noRole.Allowed, noRole.Offered));
        Assert.NotEqual(SeparationEn, En(noRole));
    }

    [Fact]
    public async Task CheckAsync_refuses_the_initiator_on_a_responsible_status()
    {
        var json = Workflow.Replace("""{ "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" } }""",
            """{ "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" }, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } }""");
        await using var db = PemsDbContextFactory.CreateInMemory("flow-sod-" + Guid.NewGuid().ToString("N"));
        var services = Services(db, json);

        var refused = await CheckAsync(services, "send-back", new FlowParties(5, 5), json);
        Assert.Equal((false, true, "Separation of duties: the workflow initiator cannot act on its approval stages."), (refused.Allowed, refused.Offered, En(refused)));
        // SCRUM-1304: anyone else acts on a responsible status only as a selected candidate of its open task (B2)
        var task = new FlowTask(1, "approval", DateTime.UtcNow, [new FlowCandidate(6, true, "RequesterManager")]);
        Assert.True((await CheckAsync(services, "send-back", new FlowParties(6, 5) { Task = task }, json)).Allowed);
        Assert.True((await CheckAsync(services, "submit", new FlowParties(5, 5), json)).Allowed);            // leaves a role status
    }

    [Fact]
    public async Task CheckAsync_without_parties_never_lets_a_separated_step_through_unchecked()
    {
        // no parties given and no record id to read them for: the step is refused, not allowed
        await using var db = PemsDbContextFactory.CreateInMemory("flow-sod-" + Guid.NewGuid().ToString("N"));
        var check = await CheckAsync(Services(db), "approve", null);
        Assert.False(check.Allowed);
        Assert.True((await CheckAsync(Services(db), "send-back", null)).Allowed);                          // a step without separation reads nothing
    }

    // ---- SCRUM-1287 review fix 1: the initiator read fails closed. Only "the history table or column is not made yet" (SQL Server 208, 207) means no initiator; any other database error
    // (a timeout, a deadlock, a lost connection) propagates, so the move fails and nothing is written. The error is thrown where the read opens its connection (no server is reached).

    [Fact]
    public void Only_a_missing_table_or_column_means_no_initiator_yet()
    {
        Assert.True(ModelFlowActors.NotMadeYet(208));    // invalid object name
        Assert.True(ModelFlowActors.NotMadeYet(207));    // invalid column name
        Assert.False(ModelFlowActors.NotMadeYet(1205));  // deadlock victim
        Assert.False(ModelFlowActors.NotMadeYet(-2));    // timeout
        Assert.False(ModelFlowActors.NotMadeYet(0));
    }

    [Fact]
    public async Task The_initiator_read_gives_none_when_the_history_is_not_made_yet()
    {
        foreach (var number in new[] { 208, 207 })
        {
            await using var db = Failing(SqlError(number));
            Assert.Null(await ModelFlowActors.InitiatorAsync(db, Flow(), ModelRecords.Parse("desk", "ticket", ModelPayload), 3, default));
        }
    }

    [Fact]
    public async Task The_initiator_read_propagates_every_other_database_error()
    {
        foreach (var number in new[] { 1205, -2 })
        {
            await using var db = Failing(SqlError(number));
            // EF may wrap a transient error (deadlock, timeout) for its execution strategy; what counts is that it is not swallowed
            var thrown = await Assert.ThrowsAnyAsync<Exception>(() => ModelFlowActors.InitiatorAsync(db, Flow(), ModelRecords.Parse("desk", "ticket", ModelPayload), 3, default));
            var sql = thrown as SqlException ?? thrown.InnerException as SqlException;
            Assert.Equal(number, sql?.Number);
        }
        await using var other = Failing(new LostConnection());
        await Assert.ThrowsAsync<LostConnection>(() => ModelFlowActors.InitiatorAsync(other, Flow(), ModelRecords.Parse("desk", "ticket", ModelPayload), 3, default));
    }

    /// <summary>A SQL Server context whose connection fails to open with <paramref name="error"/> (the server name is never resolved).</summary>
    private static PEMSDbContext Failing(Exception error) => new(new DbContextOptionsBuilder<PEMSDbContext>()
        .UseSqlServer("Server=flow-sod.invalid;Database=none;Trusted_Connection=True;TrustServerCertificate=True")
        .AddInterceptors(new FailOpen(error))
        .Options);

    private sealed class FailOpen(Exception error) : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken ct = default) => throw error;
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result) => throw error;
    }

    private sealed class LostConnection : DbException
    {
        public LostConnection() : base("the connection was lost") { }
    }

    /// <summary>A SqlException with one error of <paramref name="number"/> (SqlClient makes them only internally, so by reflection).</summary>
    private static SqlException SqlError(int number)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        static object? Default(Type t) => t.IsValueType ? Activator.CreateInstance(t) : t == typeof(string) ? "" : null;
        var errorCtor = typeof(SqlError).GetConstructors(Hidden).Where(c => c.GetParameters() is [{ ParameterType: var first }, ..] && first == typeof(int)).OrderBy(c => c.GetParameters().Length).First();
        var args = errorCtor.GetParameters().Select((p, i) => i == 0 ? (object?)number : p.Name == "errorMessage" ? $"synthetic error {number}" : p.HasDefaultValue ? p.DefaultValue : Default(p.ParameterType)).ToArray();
        var error = (SqlError)errorCtor.Invoke(args);
        var errors = (SqlErrorCollection)typeof(SqlErrorCollection).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 0).Invoke(null);
        typeof(SqlErrorCollection).GetMethod("Add", Hidden)!.Invoke(errors, [error]);
        var create = typeof(SqlException).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(m => m.Name == "CreateException" && m.GetParameters() is [{ ParameterType: var a }, { ParameterType: var b }, ..] && a == typeof(SqlErrorCollection) && b == typeof(string))
            .OrderBy(m => m.GetParameters().Length).First();
        return (SqlException)create.Invoke(null, create.GetParameters().Select((p, i) => i == 0 ? (object?)errors : i == 1 ? "16.0" : p.HasDefaultValue ? p.DefaultValue : Default(p.ParameterType)).ToArray())!;
    }
}
