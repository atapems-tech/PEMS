using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Persistence.Services.TaskManager;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Tasks;

namespace PEMS.Tests.TaskManager;

/// <summary>
/// Task Manager روی TaskItem (InMemory): دسترسی سطح-شیء (دانستن شناسه دسترسی نمی‌دهد)، گذارهای مجاز، واجد شرایط بودن مسئول
/// پیوند محدود، بایگانی، سازگاری وظایف قدیمی/جلسه/کارهای من. SCRUM-1250: نوشتن‌ها (ساخت، ویرایش، ارجاع، گذار، رتبه، Sprint، گروهی، نظر، پیوند) تعریف مدل tasks.item هستند و با اجرای برنامه آزموده می‌شوند؛ اینجا فقط خواندن‌ها.
/// </summary>
public class TaskManagerServiceTests
{
    // واحد ۱ = تعمیرات (مالک فضای MNT)، واحد ۲ = بهره‌برداری
    private const int Alice = 10, Bob = 11, Carol = 12, Dan = 13, Erin = 14;

    private sealed class Env
    {
        public required PEMSDbContext Ctx { get; init; }
        public required FakePermissionService Permissions { get; init; }
        public required TaskManagerService Tasks { get; init; }
        public int SpaceId { get; set; }
    }

    private static TaskActor A => new(1, Alice, new[] { "Engineer" }, "Alice A");
    private static TaskActor B => new(2, Bob, new[] { "Engineer" }, "Bob B");
    private static TaskActor C => new(3, Carol, new[] { "Engineer" }, "Carol C");     // Lead صریح MNT، واحد ۲
    private static TaskActor E => new(5, Erin, new[] { "Engineer" }, "Erin E");       // واحد ۲، عضو هیچ فضایی نیست
    private static TaskActor Admin => new(9, null, new[] { TaskActor.SystemAdminRole }, "Admin");

    private static async Task<Env> CreateAsync(string name, bool withSpace = true)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"TM_{name}");
        ctx.Departments.AddRange(new Department { DepartmentId = 1, Code = "MNT", Name = "Maintenance" }, new Department { DepartmentId = 2, Code = "OPS", Name = "Operations" });
        ctx.Employees.AddRange(
            new Employee { EmployeeId = Alice, FirstName = "Alice", LastName = "A", DepartmentId = 1, DisciplineId = 1 },
            new Employee { EmployeeId = Bob, FirstName = "Bob", LastName = "B", DepartmentId = 1, DisciplineId = 1 },
            new Employee { EmployeeId = Carol, FirstName = "Carol", LastName = "C", DepartmentId = 2, DisciplineId = 1 },
            new Employee { EmployeeId = Dan, FirstName = "Dan", LastName = "D", DepartmentId = 1, DisciplineId = 1, IsActive = false },
            new Employee { EmployeeId = Erin, FirstName = "Erin", LastName = "E", DepartmentId = 2, DisciplineId = 1 });
        ctx.Users.AddRange(
            new ApplicationUser { Id = 1, UserName = "alice", EmployeeId = Alice },
            new ApplicationUser { Id = 2, UserName = "bob", EmployeeId = Bob },
            new ApplicationUser { Id = 3, UserName = "carol", EmployeeId = Carol },
            new ApplicationUser { Id = 5, UserName = "erin", EmployeeId = Erin },
            new ApplicationUser { Id = 9, UserName = "admin" });
        await ctx.SaveChangesAsync();

        var permissions = new FakePermissionService();
        var env = new Env
        {
            Ctx = ctx,
            Permissions = permissions,
            Tasks = new TaskManagerService(ctx, permissions, new FakeNumberingService())
        };
        if (withSpace)
        {
            env.SpaceId = await TaskSpaceSeed.AddAsync(ctx, "MNT", "Maintenance", ownerDepartmentId: 1, leadEmployeeId: Carol);   // SCRUM-1250: the spaces are set up through the model tasks.work-space
        }
        return env;
    }

    private static async Task<int> CreateItemAsync(Env env, TaskActor actor, string title = "Pump overhaul", int? assignee = null)
    {
        var status = await env.Ctx.WorkItemStatuses.Where(s => s.WorkSpaceId == env.SpaceId && s.Category == WorkItemStatusCategories.ToDo).OrderBy(s => s.SortOrder).FirstAsync();
        var type = await env.Ctx.WorkItemTypes.Where(t => t.WorkSpaceId == env.SpaceId && !t.IsSubtask).OrderBy(t => t.SortOrder).FirstAsync();
        var n = await env.Ctx.TaskItems.CountAsync() + 1;
        var item = new TaskItem
        {
            Title = title, Priority = "Normal", Status = TaskItemStatuses.Open, IsActive = true, CreatedDate = DateTime.Now, WorkSpaceId = env.SpaceId, WorkItemTypeId = type.WorkItemTypeId,
            WorkItemStatusId = status.WorkItemStatusId, ItemKey = "MNT-" + n, Rank = n, AssignedToEmployeeId = assignee, ReporterEmployeeId = actor.EmployeeId, AssignedByApplicationUserId = actor.UserId,
            AssignedByName = actor.DisplayName
        };
        env.Ctx.TaskItems.Add(item);
        await env.Ctx.SaveChangesAsync();
        return item.TaskItemId;
    }

    private static async Task<int> CreatePersonalAsync(Env env, TaskActor actor, string title, int? assignee)
    {
        var item = new TaskItem { Title = title, Priority = "Normal", Status = TaskItemStatuses.Open, IsActive = true, CreatedDate = DateTime.Now, AssignedToEmployeeId = assignee, ReporterEmployeeId = actor.EmployeeId, AssignedByApplicationUserId = actor.UserId };
        env.Ctx.TaskItems.Add(item);
        await env.Ctx.SaveChangesAsync();
        return item.TaskItemId;
    }

    // ============================================================================ object-level access

    [Fact]
    public async Task KnowingAnId_GivesNoAccess_OutsidersAndAdminsGetNotFound()
    {
        var env = await CreateAsync(nameof(KnowingAnId_GivesNoAccess_OutsidersAndAdminsGetNotFound));
        var id = await CreateItemAsync(env, A);

        Assert.Null(await env.Tasks.GetDetailAsync(id, E));
        Assert.Null(await env.Tasks.GetHistoryAsync(id, E));
        Assert.Equal(0, (await env.Tasks.QueryAsync(new WorkItemQuery(), E)).TotalCount);
        Assert.Null(await env.Tasks.GetBacklogAsync("MNT", E));

        // SystemAdmin فقط پیکربندی می‌کند؛ دسترسی ضمنی به وظایف ندارد
        Assert.Null(await env.Tasks.GetDetailAsync(id, Admin));

        // عضو ضمنی (واحد مالک) و Lead صریح می‌بینند
        Assert.NotNull(await env.Tasks.GetDetailAsync(id, B));
        Assert.NotNull(await env.Tasks.GetDetailAsync(id, C));
        Assert.True((await env.Tasks.GetDetailAsync(id, B))!.CanComment);
        Assert.False((await env.Tasks.GetDetailAsync(id, B))!.CanEdit);
    }

    [Fact]
    public async Task PersonalTask_IsVisibleOnlyToInvolvedPeople()
    {
        var env = await CreateAsync(nameof(PersonalTask_IsVisibleOnlyToInvolvedPeople));
        var id = await CreatePersonalAsync(env, A, "Call vendor", Carol);

        Assert.NotNull(await env.Tasks.GetDetailAsync(id, A));          // ارجاع‌دهنده
        Assert.NotNull(await env.Tasks.GetDetailAsync(id, C));          // مسئول
        Assert.Null(await env.Tasks.GetDetailAsync(id, B));             // هم‌واحد ولی درگیر نیست
    }

    // ============================================================================ links

    [Fact]
    public async Task Links_ToItemsTheViewerCannotSee_ShowARestrictedPlaceholder()
    {
        var env = await CreateAsync(nameof(Links_ToItemsTheViewerCannotSee_ShowARestrictedPlaceholder));
        var item = await CreateItemAsync(env, A);
        var personal = await CreatePersonalAsync(env, C, "Secret prep", Alice);
        env.Ctx.WorkItemLinks.Add(new WorkItemLink { SourceTaskItemId = item, LinkType = WorkItemLinkTypes.Blocks, TargetTaskItemId = personal });   // SCRUM-1250: the link write is the model tasks.link now
        await env.Ctx.SaveChangesAsync();

        var asAlice = (await env.Tasks.GetDetailAsync(item, A))!.Links.Single();
        Assert.True(asAlice.OtherVisible);
        Assert.Equal("Secret prep", asAlice.OtherTitle);

        var asBob = (await env.Tasks.GetDetailAsync(item, B))!.Links.Single();
        Assert.False(asBob.OtherVisible);
        Assert.Null(asBob.OtherTitle);
        Assert.Equal(0, asBob.OtherId);
    }

    // ============================================================================ archive

    [Fact]
    public async Task Archived_HidesFromListsAndMyWork()
    {
        var env = await CreateAsync(nameof(Archived_HidesFromListsAndMyWork));
        var id = await CreateItemAsync(env, A, assignee: Bob);
        var legacy = new TaskService(env.Ctx, null!);
        Assert.Equal(1, await legacy.GetOpenActionItemCountAsync(2));

        (await env.Ctx.TaskItems.SingleAsync()).IsActive = false;   // SCRUM-1250: the archive is the toggle of tasks.item
        await env.Ctx.SaveChangesAsync();
        Assert.Equal(0, await legacy.GetOpenActionItemCountAsync(2));
        Assert.Empty((await legacy.GetMyActionItemsAsync(2)).Items);
        Assert.Equal(0, (await env.Tasks.QueryAsync(new WorkItemQuery(), A)).TotalCount);
        Assert.Equal(1, (await env.Tasks.QueryAsync(new WorkItemQuery { IncludeArchived = true }, A)).TotalCount);
        Assert.False((await env.Tasks.GetDetailAsync(id, A))!.CanEdit);                                 // بایگانی‌شده فقط‌خواندنی
    }

    // ============================================================================ legacy compatibility

    [Fact]
    public async Task MeetingActionItems_AndLegacyLists_KeepWorking()
    {
        var env = await CreateAsync(nameof(MeetingActionItems_AndLegacyLists_KeepWorking), withSpace: false);
        var legacy = new TaskService(env.Ctx, null!);
        var id = await legacy.CreateAsync("Follow up minutes", null, Bob, DateTime.Today.AddDays(2), "High", "Meeting", 7, 1, "Alice A");

        var t = await env.Ctx.TaskItems.SingleAsync();
        Assert.True(t.IsActive);
        Assert.Null(t.WorkSpaceId);
        Assert.Single(await legacy.GetForRelatedAsync("Meeting", 7));
        Assert.Single((await legacy.GetMyActionItemsAsync(2)).Items);
        Assert.Single((await legacy.GetAssignedByMeAsync(1)).Items);

        var detail = (await env.Tasks.GetDetailAsync(id, B))!;
        Assert.True(detail.IsLegacy);
        Assert.Equal("Meeting", detail.RelatedType);
        Assert.Equal(new[] { "InProgress", "Completed", "Cancelled" }, detail.AllowedTransitions.Select(x => x.Value).ToArray());
        Assert.Null(await env.Tasks.GetDetailAsync(id, C));
    }
}
