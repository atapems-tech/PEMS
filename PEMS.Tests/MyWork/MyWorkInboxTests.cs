using Microsoft.AspNetCore.Mvc;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;
using PEMS.Web.Helpers;

namespace PEMS.Tests.MyWork;

/// <summary>
/// «کارهای من»: سرویس MyWorkService + لینک رکورد + کنترلر. چه کاری برای چه کسی باز است در ModelInboxTests آزموده می‌شود؛ اینجا ترتیب، فیلتر، شمارنده‌ها و صفحه‌بندی،
/// و اینکه هویت فقط از Principal سمت سرور بیاید.
/// </summary>
public class MyWorkInboxTests
{
    private static readonly string[] Approver = ["Approver"];
    private static readonly DateTime Now = DateTime.Now;

    // ---------------------------------------------------------------- MyWorkService

    [Fact]
    public async Task Service_SortsOverdueFirst_FiltersByModule_AndSummaryCountsWholeInbox()
    {
        var svc = new MyWorkService([new ModelSource(ModelItem(1, "SlaNone", Now), ModelItem(2, "SlaOk", Now, Now.AddHours(48)), ModelItem(3, "SlaLate", Now.AddHours(-10), Now.AddHours(-6), overdue: true))]);

        var all = await svc.GetApprovalsAsync(5, Approver, null, false, false, 1, 50);
        Assert.Equal(["SlaLate", "SlaOk", "SlaNone"], all.Page.Items.Select(i => i.Module));   // عقب‌افتاده اول، بعد مهلت‌دار
        Assert.Equal((3, 1), (all.Summary.Total, all.Summary.Overdue));

        var one = await svc.GetApprovalsAsync(5, Approver, "slaok", false, false, 1, 50);   // فیلتر بی‌تفاوت به حروف
        Assert.Single(one.Page.Items);
        Assert.Equal((3, 3), (one.Summary.Total, one.Summary.ByModule.Count));   // شمارنده‌ها به فیلتر وابسته نیستند

        var overdue = await svc.GetApprovalsAsync(5, Approver, null, true, false, 1, 50);
        Assert.True(Assert.Single(overdue.Page.Items).IsOverdue);
    }

    [Fact]
    public async Task Service_IsPaged_AndPageSizeIsNormalized()
    {
        var svc = new MyWorkService([new ModelSource(Enumerable.Range(1, 23).Select(i => ModelItem(i, "Bulk" + i, Now)).ToArray())]);

        var p1 = await svc.GetApprovalsAsync(5, Approver, null, false, false, 1, 20);
        var p2 = await svc.GetApprovalsAsync(5, Approver, null, false, false, 2, 20);
        var weird = await svc.GetApprovalsAsync(5, Approver, null, false, false, -4, 7);   // اندازه‌ی غیرمجاز → پیش‌فرض، صفحه‌ی نامعتبر → ۱

        Assert.Equal(20, p1.Page.Items.Count);
        Assert.Equal(3, p2.Page.Items.Count);
        Assert.Equal(23, p1.Page.TotalCount);
        Assert.Equal(1, weird.Page.Page);
        Assert.Equal(PEMS.Application.Common.DataGridPageSize.Default, weird.Page.PageSize);
        Assert.Empty(p1.Page.Items.Select(x => x.WorkflowInstanceStageId).Intersect(p2.Page.Items.Select(x => x.WorkflowInstanceStageId)));
    }

    [Fact]
    public async Task PersonalAssignment_IsSortedBeforeRoleQueue_AndFilterable()
    {
        var svc = new MyWorkService([new ModelSource(ModelItem(1, "QueueMod", Now.AddDays(-30)), ModelItem(2, "SeatMod", Now, personal: true))]);

        var all = await svc.GetApprovalsAsync(10, Approver, null, false, false, 1, 50);
        Assert.Equal((2, 1), (all.Summary.Total, all.Summary.Personal));
        Assert.Equal(["SeatMod", "QueueMod"], all.Page.Items.Select(i => i.Module));   // شخصی اول، با اینکه جدیدتر است

        var mine = await svc.GetApprovalsAsync(10, Approver, null, false, true, 1, 50);
        Assert.Single(mine.Page.Items);
        Assert.True(mine.PersonalOnly);
        Assert.Equal(2, mine.Summary.Total);   // شمارنده‌ها همچنان کل کارتابل
    }

    /// <summary>IsOverdue is only meaningful when a time limit is configured, so the summary says how many tasks have one.</summary>
    [Fact]
    public async Task Summary_WithSla_CountsOnlyStagesThatHaveATimeLimit()
    {
        var none = await new MyWorkService([new ModelSource(ModelItem(1, "NoSlaA", Now), ModelItem(2, "NoSlaB", Now))]).GetSummaryAsync(5, Approver);
        Assert.Equal((2, 0, 0), (none.Total, none.WithSla, none.Overdue));
        var one = await new MyWorkService([new ModelSource(ModelItem(1, "SlaX", Now, Now.AddHours(24)), ModelItem(2, "NoSlaY", Now))]).GetSummaryAsync(5, Approver);
        Assert.Equal((2, 1), (one.Total, one.WithSla));
    }

    // ---------------------------------------------------------------- sidebar

    [Fact]
    public void Sidebar_HasMyWorkLink_RightAfterDashboard_AndNotInsideAnyVisibilityGate()
    {
        // B12 (SCRUM-1142): the sidebar is the menu definition (the former sidebar view is gone)
        var top = PEMS.Tests.TestSupport.ShippedMenu.All.Where(i => i.ParentKey == null).OrderBy(i => i.SortOrder).ToList();
        var dash = top.FindIndex(i => i.Key == "home");
        var mine = top.FindIndex(i => i.ExternalPath == "/p/my-work");   // My Work is a definition page (SCRUM-730)

        Assert.True(dash >= 0 && mine > dash, "My Work link must follow the Dashboard link");
        Assert.Equal("Always", top[dash].VisibilityRule);
        Assert.Equal("Always", top[mine].VisibilityRule);           // همان‌طور که Dashboard بدون شرط است؛ صفحه فقط کارهای خودِ کاربر را نشان می‌دهد
        Assert.True(mine - dash <= 2, "My Work link must sit directly under the dashboards");
    }

    // ---------------------------------------------------------------- SCRUM-1303 (C3): other sources (model flows) join before the filters, summary, sort and paging

    private sealed class ModelSource(params MyApprovalItemDto[] items) : IMyWorkSource
    {
        public Task<IReadOnlyList<MyApprovalItemDto>> PendingAsync(int employeeId, IReadOnlyList<string> roles, CancellationToken ct) => Task.FromResult<IReadOnlyList<MyApprovalItemDto>>(items);
    }

    private static MyApprovalItemDto ModelItem(int task, string module, DateTime assigned, DateTime? due = null, bool overdue = false, bool personal = false) => new()
    {
        WorkflowInstanceStageId = -task, Module = module, ModuleTitle = "Desk", ModuleTitleFa = "میز", BusinessObjectType = module + ".request", BusinessObjectId = task,
        StageName = "Draft", StageNameFa = "پیش‌نویس", AssignedDate = assigned, DueDate = due, IsOverdue = overdue, IsPersonal = personal,
    };

    [Fact]
    public async Task Items_of_every_source_are_merged_then_filtered_sorted_and_paged_as_before()
    {
        var source = new ModelSource(Enumerable.Range(1, 22).Select(i => ModelItem(i, "desk", DateTime.Now.AddHours(-i)))
            .Append(ModelItem(99, "desk", DateTime.Now.AddHours(-10), DateTime.Now.AddHours(-6), overdue: true)).ToArray());
        var svc = new MyWorkService([new ModelSource(ModelItem(50, "SlaOk", DateTime.Now, DateTime.Now.AddHours(48))), source]);

        var p1 = await svc.GetApprovalsAsync(5, Approver, null, false, false, 1, 20);
        var p2 = await svc.GetApprovalsAsync(5, Approver, null, false, false, 2, 20);

        Assert.Equal(24, p1.Page.TotalCount);
        Assert.Equal(-99, p1.Page.Items[0].WorkflowInstanceStageId);   // overdue first, whichever source it comes from
        Assert.Equal("SlaOk", p1.Page.Items[1].Module);                // then by due date: the task with an SLA before the items without one
        Assert.Equal(20, p1.Page.Items.Count);
        Assert.Equal(4, p2.Page.Items.Count);
        Assert.Empty(p1.Page.Items.Select(x => x.WorkflowInstanceStageId).Intersect(p2.Page.Items.Select(x => x.WorkflowInstanceStageId)));
    }

    [Fact]
    public async Task The_overdue_and_module_filters_apply_to_model_items()
    {
        var svc = new MyWorkService([new ModelSource(ModelItem(3, "SlaNone", Now)), new ModelSource(ModelItem(1, "desk", DateTime.Now.AddHours(-10), DateTime.Now.AddHours(-6), overdue: true), ModelItem(2, "shop", DateTime.Now))]);

        var overdue = await svc.GetApprovalsAsync(5, Approver, null, true, false, 1, 50);
        Assert.Equal(-1, Assert.Single(overdue.Page.Items).WorkflowInstanceStageId);

        var shop = await svc.GetApprovalsAsync(5, Approver, "SHOP", false, false, 1, 50);
        Assert.Equal(-2, Assert.Single(shop.Page.Items).WorkflowInstanceStageId);
        Assert.Equal(3, shop.Summary.Total);
    }

    [Fact]
    public async Task The_summary_counts_model_items()
    {
        var svc = new MyWorkService([new ModelSource(ModelItem(3, "SlaOk", Now, Now.AddHours(48))), new ModelSource(ModelItem(1, "desk", DateTime.Now.AddHours(-10), DateTime.Now.AddHours(-6), overdue: true), ModelItem(2, "desk", DateTime.Now, personal: true))]);

        var summary = await svc.GetSummaryAsync(5, Approver);

        Assert.Equal((3, 1, 1, 2), (summary.Total, summary.Overdue, summary.Personal, summary.WithSla));
        Assert.Equal(2, summary.ByModule["desk"]);
        Assert.Equal(1, summary.ByModule["SlaOk"]);
    }

    // ---------------------------------------------------------------- record links

    [Theory]
    [InlineData("permits.permit", "permits.permit-approval", 7, "/Permit/Details/7")]
    [InlineData("documents.technical-query", "documents.technical-query-response", 9, "/p/technical-query-details?id=9")]
    [InlineData("supply.contract", "supply.contract-finalization", 14, "/p/contract-details?id=14")]
    [InlineData("warehouse.irn", "warehouse.irn-hold-resolution", 15, "/Warehouse/IrnReceipt/Details/15")]
    [InlineData("work.work-order", "work.work-order-review", 18, "/WorkOrder/Details/18")]
    [InlineData("work.work-order", null, 16, "/work/work-order/16")]   // the flow of the model itself: its record
    public void Links_open_the_page_of_the_flow_beside_a_record_or_the_record(string type, string? flow, int id, string expected)
        => Assert.Equal(expected, WorkflowTaskLinks.TryGetPath(type, id, ShippedTargets(), flow));

    /// <summary>SCRUM-1250 (wave 2g): the link targets the shipped module core declares (settings.linkTargets), as the module settings read them.</summary>
    private static Dictionary<string, string> ShippedTargets()
        => ((System.Text.Json.Nodes.JsonObject)PEMS.Tests.TestSupport.ShippedDefinitions.Payload("module", "core")["settings"]!["linkTargets"]!).ToDictionary(x => x.Key, x => x.Value!.GetValue<string>());

    [Theory]
    [InlineData("Unknown", null, 5)]
    [InlineData("", null, 5)]
    [InlineData(null, null, 5)]
    [InlineData("permits.permit", "permits.unknown", 5)]
    [InlineData("permits.permit", "permits.permit-approval", 0)]
    [InlineData("permits.permit", "permits.permit-approval", -3)]
    [InlineData("../../Admin/Users", null, 5)]
    [InlineData("permits.permit/../Admin", null, 5)]
    public void Links_UnknownOrUnsafeInput_YieldsNoLink(string? type, string? flow, int id)
        => Assert.Null(WorkflowTaskLinks.TryGetPath(type, id, ShippedTargets(), flow));

    // ---------------------------------------------------------------- controller: identity comes from the server principal

    private sealed class Ctxt : ICurrentUserContext
    {
        public int? UserId { get; init; }
        public int? EmployeeId { get; init; }
        public IReadOnlyList<string> Roles { get; init; } = Array.Empty<string>();
    }

    private sealed class SpyMyWork : IMyWorkService
    {
        public (int Emp, string[] Roles, string? Module, bool Overdue, bool Personal, int Page, int Size)? Last;
        public Task<MyApprovalsSummaryDto> GetSummaryAsync(int employeeId, IReadOnlyList<string> roles) => Task.FromResult(new MyApprovalsSummaryDto());
        public Task<MyApprovalsPageDto> GetApprovalsAsync(int employeeId, IReadOnlyList<string> roles, string? module, bool overdueOnly, bool personalOnly, int page, int pageSize)
        {
            Last = (employeeId, roles.ToArray(), module, overdueOnly, personalOnly, page, pageSize);
            return Task.FromResult(new MyApprovalsPageDto());
        }
    }

    private sealed class FakeNotifications : INotificationService
    {
        public int? UnreadAskedFor;
        public Task<int> GetUnreadCountAsync(int userId) { UnreadAskedFor = userId; return Task.FromResult(4); }
        public Task CreateAsync(int userId, string title, string message, string? linkUrl = null, string? relatedType = null, int? relatedId = null) => throw new NotSupportedException();
        public Task<PagedResult<NotificationDto>> GetInboxAsync(int userId, string? filter, int page, int pageSize) => throw new NotSupportedException();
        public Task<bool> MarkAsReadAsync(int userId, int notificationId) => throw new NotSupportedException();
        public Task MarkAllAsReadAsync(int userId) => throw new NotSupportedException();
        public Task<string?> OpenAsync(int userId, int notificationId) => throw new NotSupportedException();
        public Task<bool> DismissAsync(int userId, int notificationId) => throw new NotSupportedException();
        public Task DismissAllAsync(int userId) => throw new NotSupportedException();
        public Task MarkRelatedReadAsync(int userId, string relatedType, int relatedId) => throw new NotSupportedException();
        public Task ResolveRelatedAsync(int? userId, string relatedType, int relatedId) => throw new NotSupportedException();
    }

}
