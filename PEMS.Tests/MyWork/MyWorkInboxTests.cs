using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;
using PEMS.Web.Helpers;

namespace PEMS.Tests.MyWork;

/// <summary>
/// "My work": MyWorkService and the link of a record. Which work is open for whom is in ModelInboxTests; here order, filter, counters and paging, and
/// that the identity comes only from the principal of the server.
/// </summary>
public class MyWorkInboxTests
{
    private static readonly string[] Approver = ["Approver"];
    private static readonly DateTime Now = DateTime.Now;

    // ---------------------------------------------------------------- MyWorkService

    [Fact]
    public async Task Open_work_is_overdue_first_then_personal_then_by_due_date()
    {
        var svc = new MyWorkService([new ModelSource(ModelItem(1, "Queue", Now.AddDays(-30)), ModelItem(2, "Due", Now, Now.AddHours(48)), ModelItem(4, "Seat", Now, personal: true),
            ModelItem(3, "Late", Now.AddHours(-10), Now.AddHours(-6), overdue: true))]);

        Assert.Equal(["Late", "Seat", "Due", "Queue"], (await svc.OpenAsync(5, Approver)).Select(i => i.Module));   // a personal one first, although it is newer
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
        Assert.Equal("Always", top[mine].VisibilityRule);           // without a condition, as the dashboard; the page shows only the user's own work
        Assert.True(mine - dash <= 2, "My Work link must sit directly under the dashboards");
    }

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
    public async Task Items_of_every_source_are_merged_and_none_is_left_out()
    {
        var source = new ModelSource(Enumerable.Range(1, 1200).Select(i => ModelItem(i, "desk", DateTime.Now.AddHours(-i)))
            .Append(ModelItem(9999, "desk", DateTime.Now.AddHours(-10), DateTime.Now.AddHours(-6), overdue: true)).ToArray());
        var svc = new MyWorkService([new ModelSource(ModelItem(5000, "SlaOk", DateTime.Now, DateTime.Now.AddHours(48))), source]);

        var open = await svc.OpenAsync(5, Approver);

        Assert.Equal(1202, open.Count);
        Assert.Equal(-9999, open[0].WorkflowInstanceStageId);   // overdue first, whichever source it comes from
        Assert.Equal("SlaOk", open[1].Module);                  // then by due date: the task with a time limit before the items without one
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
    [InlineData("permits.permit", "permits.permit-approval", 7, "/p/permit-details?id=7")]
    [InlineData("documents.technical-query", "documents.technical-query-response", 9, "/p/technical-query-details?id=9")]
    [InlineData("supply.contract", "supply.contract-finalization", 14, "/p/contract-details?id=14")]
    [InlineData("warehouse.irn", "warehouse.irn-hold-resolution", 15, "/p/irn-details?id=15")]
    [InlineData("work.work-order", "work.work-order-review", 18, "/p/work-order-details?id=18")]
    [InlineData("work.work-order", null, 16, "/work/work-order/16")]   // the flow of the model itself: its record
    public void Links_open_the_page_of_the_flow_beside_a_record_or_the_record(string type, string? flow, int id, string expected)
        => Assert.Equal(expected, WorkflowTaskLinks.TryGetPath(type, id, ShippedTargets(), flow));

    /// <summary>SCRUM-1250 (wave 2g): the link targets the shipped modules declare (settings.linkTargets), as the module settings read them.</summary>
    private static Dictionary<string, string> ShippedTargets()
        => PEMS.Tests.TestSupport.ShippedDefinitions.Settings("linkTargets").ToDictionary(x => x.Key, x => x.Value!.GetValue<string>());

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
}
