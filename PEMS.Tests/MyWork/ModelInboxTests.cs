using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;
using PEMS.Web.Functions.Workspace;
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
    private static readonly RecordType Type = ModelRecords.Parse("desk", "request", ModelPayload);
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
        Assert.Equal(ModelInbox.MaxPerModel, items.Count);
    }

    [Fact]
    public void At_most_200_items_per_model()
    {
        Assert.Equal(200, ModelInbox.MaxPerModel);
        Assert.Equal(200, Items(Enumerable.Range(1, 250).Select(i => Row(i, "draft", i)).ToArray()).Count);
    }

    [Fact]
    public void Model_row_ids_never_collide_with_platform_rows()
    {
        var items = Items(Row(7, "draft", 70), Row(8, "draft", 1));

        Assert.Equal(new[] { -70, -1 }, items.Select(i => i.WorkflowInstanceStageId));   // platform rows are WorkflowInstanceStage ids, always positive
        Assert.All(items, i => Assert.Equal(0, i.WorkflowInstanceId));
    }

    private sealed class OnePage(IReadOnlyList<MyApprovalItemDto> items) : IMyWorkService
    {
        public Task<MyApprovalsSummaryDto> GetSummaryAsync(int employeeId, IReadOnlyList<string> roles) => Task.FromResult(new MyApprovalsSummaryDto());
        public Task<MyApprovalsPageDto> GetApprovalsAsync(int employeeId, IReadOnlyList<string> roles, string? module, bool overdueOnly, bool personalOnly, int page, int pageSize)
            => Task.FromResult(new MyApprovalsPageDto { Page = new PagedResult<MyApprovalItemDto> { Items = items.Where(_ => page == 1).ToList(), Page = page, PageSize = pageSize, TotalCount = items.Count } });
    }

    [Fact]
    public async Task The_module_and_stage_labels_follow_the_culture()
    {
        // the model module has no resx key MyWork_Module_desk, so the localizer is never asked
        var operations = new MyWorkFunctions(new OnePage(Items(Row(7, "draft", 70))), null!, null!, null!);

        var fa = Assert.Single(await operations.ApprovalsAsync(Me, ["Desk.Requester"], "fa"));
        Assert.Equal(("میز خدمت", "پیش‌نویس"), (fa.ModuleLabel, fa.Stage));
        var en = Assert.Single(await operations.ApprovalsAsync(Me, ["Desk.Requester"], "en"));
        Assert.Equal(("Help desk", "Draft"), (en.ModuleLabel, en.Stage));
        Assert.Equal("/desk/request/7", en.RecordPath);
    }

    [Theory]
    [InlineData("desk", "desk.request", 7, "/desk/request/7")]
    [InlineData("services", "services.taxi-request", 12, "/services/taxi-request/12")]
    public void Links_MapModelKeys(string module, string type, int id, string expected)
        => Assert.Equal(expected, WorkflowTaskLinks.TryGetPath(module, type, id));
}
