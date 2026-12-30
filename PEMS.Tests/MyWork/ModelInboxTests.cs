using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;
using PEMS.Web.Helpers;
using PEMS.Web.Services;

namespace PEMS.Tests.MyWork;

/// <summary>
/// SCRUM-1303 (redesign C3): the tasks of model flows in MyWork, through the pure <see cref="ModelInbox.Items"/> and the gate <see cref="ModelInbox.GateAsync"/>: a record is listed when the user
/// may take a step out of its status (the gate, on a responsible status a selected candidate who is not the initiator, then the condition); the row key is minus the task id; the labels are
/// the module's and the status's titles in the user's language; the record links to <c>/m/x/{id}</c>. Synthetic slugs only (desk.request).
/// </summary>
public sealed class ModelInboxTests
{
    private const string Workflow = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true, "slaHours": 4 },
            { "slug": "manager-approval", "title": { "en": "Manager approval", "fa": "تأیید مدیر" }, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "manager-approval", "roles": [ "Desk.Requester" ] },
            { "slug": "cancel", "title": { "en": "Cancel", "fa": "لغو" }, "from": [ "draft" ], "to": "done", "roles": [ "Desk.Requester" ] },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "manager-approval" ], "to": "done" } ] }
        """;

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const int Me = 5;
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0);
    private static readonly ModelFlow Flow = ModelFlow.Parse("desk.request", Workflow)!;
    private static readonly RecordModel Type = ModelRecords.Parse("desk", "request", ModelPayload);
    private static readonly IReadOnlySet<string> AllOpen = new HashSet<string> { "submit", "cancel", "approve" };

    private static InboxRow Row(int id, string stage, int task, int? initiator = null, bool selected = false, DateTime? entered = null)
        => new(new Dictionary<string, object?> { ["id"] = id, ["title"] = "Request " + id, ["stage"] = stage }, task, stage, entered ?? Now.AddHours(-1), initiator, selected);

    private static IReadOnlyList<MyApprovalItemDto> Items(params InboxRow[] rows)
        => ModelInbox.Items(Type, Flow, rows, AllOpen, Me, (_, _) => true, "Help desk", "میز خدمت", Now);

    [Fact]
    public void A_record_whose_status_the_user_acts_in_is_listed()
    {
        var items = Items(Row(7, "draft", 70, entered: Now.AddHours(-5)), Row(8, "manager-approval", 80, initiator: 9, selected: true));

        var draft = items.Single(i => i.BusinessObjectId == 7);
        Assert.Equal(("desk", "desk.request", false), (draft.Module, draft.BusinessObjectType, draft.IsPersonal));
        Assert.Equal(Now.AddHours(-5), draft.AssignedDate);
        Assert.Equal(Now.AddHours(-1), draft.DueDate);   // entered plus the status's 4 SLA hours
        Assert.True(draft.IsOverdue);
        Assert.True(items.Single(i => i.BusinessObjectId == 8).IsPersonal);   // a responsible status is the user's own task, as an old candidate task
    }

    [Fact]
    public void A_record_in_a_final_status_is_not()
        => Assert.Empty(Items(Row(7, "done", 70)));

    [Fact]
    public void A_user_who_is_not_a_selected_candidate_does_not_see_it()
        => Assert.Empty(Items(Row(8, "manager-approval", 80, initiator: 9, selected: false)));

    [Fact]
    public void The_initiator_does_not_see_their_own_responsible_task()
    {
        Assert.Empty(Items(Row(8, "manager-approval", 80, initiator: Me, selected: true)));
        Assert.Single(Items(Row(8, "manager-approval", 80, initiator: 9, selected: true)));
    }

    private sealed class CountingAccess : IDefinitionAccess
    {
        public int Calls;
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) { Interlocked.Increment(ref Calls); return Task.FromResult(true); }
    }

    [Fact]
    public async Task The_permission_gate_runs_once_per_transition_not_per_row()
    {
        var access = new CountingAccess();
        var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(access).BuildServiceProvider();

        var open = await ModelInbox.GateAsync(services, Type, Flow, ["Desk.Requester"], default);
        var items = ModelInbox.Items(Type, Flow, Enumerable.Range(1, 500).Select(i => Row(i, "draft", i)).ToList(), open, Me, (_, _) => true, "Help desk", "میز خدمت", Now);

        Assert.Equal(2, access.Calls);   // submit and cancel; approve leaves a responsible status, where only its candidates are checked
        Assert.True(open.SetEquals(["submit", "cancel", "approve"]));
        Assert.Equal(500, items.Count);
    }

    [Theory]   // every open task is listed, however many rows the user may not act on come first
    [InlineData(450, 1500, 2, 1050)]
    [InlineData(5000, 5000, 6, 0)]
    [InlineData(0, 0, 1, 0)]
    public async Task Pages_are_read_to_the_end(int refused, int total, int read, int found)
    {
        var pages = 0;
        var items = await ModelInbox.CollectAsync(page =>
        {
            Assert.Equal(pages++, page);
            return Task.FromResult<IReadOnlyList<InboxRow>>(Enumerable.Range(1, total).Skip(page * ModelInbox.PageRows).Take(ModelInbox.PageRows).Select(i => Row(i, "draft", i)).ToList());
        }, rows => ModelInbox.Items(Type, Flow, rows, AllOpen, Me, (_, record) => (int)record["id"]! > refused, "Help desk", "میز خدمت", Now));

        Assert.Equal((found, read), (items.Count, pages));
        if (found > 0) Assert.Equal(refused + 1, items[0].BusinessObjectId);
    }

    [Fact]
    public void A_condition_that_cannot_be_worked_out_leaves_the_task_listed()   // SCRUM-1417: the move refuses and says why
        => Assert.True(ModelInbox.Holds(Flow.Transitions[0] with { Condition = "record.title > 1" }, Row(7, "draft", 70).Record, ["Desk.Requester"], "desk.agent"));

    [Fact]
    public void Model_row_ids_never_collide_with_platform_rows()
    {
        var items = Items(Row(7, "draft", 70), Row(8, "draft", 1));

        Assert.Equal(new[] { -70, -1 }, items.Select(i => i.WorkflowInstanceStageId));   // platform rows are WorkflowInstanceStage ids, always positive
        Assert.All(items, i => Assert.Equal(0, i.WorkflowInstanceId));
    }

    [Fact]
    public void The_module_and_stage_labels_follow_the_culture()
    {
        // the model module has a title of its own, so the text of a module key is never asked
        Dictionary<string, object?> Of(string culture) => FlowTasksProvider.Row(Assert.Single(Items(Row(7, "draft", 70))), null, culture, (_, _) => throw new InvalidOperationException("not asked"));

        Assert.Equal(("میز خدمت", "پیش‌نویس"), ((string)Of("fa")["moduleLabel"]!, (string)Of("fa")["stage"]!));
        Assert.Equal(("Help desk", "Draft"), ((string)Of("en")["moduleLabel"]!, (string)Of("en")["stage"]!));
        Assert.Equal("/desk/request/7", Of("en")["recordPath"]);
    }

    [Theory]   // a reader sees the title of the record; without a title (or the right to it) its number
    [InlineData("title", "Request 7")]
    [InlineData(null, "7")]
    public void A_task_is_named_by_the_title_of_its_record(string? titleField, string shown)
    {
        var item = Assert.Single(ModelInbox.Items(Type with { TitleField = titleField }, Flow, [Row(7, "draft", 70)], AllOpen, Me, (_, _) => true, "Help desk", "میز خدمت", Now));

        Assert.Equal(shown, FlowTasksProvider.Row(item, null, "en", (key, _) => key)["record"]);
    }

    [Theory]
    [InlineData("desk", "desk.request", 7, "/desk/request/7")]
    [InlineData("services", "services.taxi-request", 12, "/services/taxi-request/12")]
    public void Links_MapModelKeys(string module, string type, int id, string expected)
        => Assert.Equal(expected, WorkflowTaskLinks.TryGetPath(type, id, null));
}
