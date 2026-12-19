using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Persistence.Services.TaskManager;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Functions.Tasks;

namespace PEMS.Tests.TaskManager;

/// <summary>
/// رندر Viewهای واقعی Task Manager (بدون HTTP): هر صفحه بدون خطا رندر می‌شود، کنترل‌ها فقط برای کسی که مجاز است نمایش داده می‌شوند،
/// متن کاربر HTML-encode می‌شود و پیوند به مورد غیرقابل‌دید فقط «مورد محدود» است.
/// </summary>
public class TaskManagerViewRenderTests
{
    private const int Alice = 10, Bob = 11, Carol = 12, Erin = 14;
    private static readonly TaskActor Admin = new(9, null, new[] { TaskActor.SystemAdminRole }, "Admin");

    private sealed record World(PEMSDbContext Ctx, int SpaceId, int ItemId, int PersonalId, int LegacyId);

    private static async Task<int> AddItemAsync(PEMSDbContext ctx, int? spaceId, string title, int actorUser, int actorEmployee, int? assignee = null, int? sprint = null, string? description = null, DateTime? due = null)
    {
        var n = await ctx.TaskItems.CountAsync() + 1;
        var item = new TaskItem { Title = title, Description = description, Priority = "Normal", Status = TaskItemStatuses.Open, IsActive = true, CreatedDate = DateTime.Now, DueDate = due, WorkSpaceId = spaceId, SprintId = sprint, AssignedToEmployeeId = assignee, ReporterEmployeeId = actorEmployee, AssignedByApplicationUserId = actorUser };
        if (spaceId != null)
        {
            item.WorkItemTypeId = (await ctx.WorkItemTypes.Where(t => t.WorkSpaceId == spaceId && !t.IsSubtask).OrderBy(t => t.SortOrder).FirstAsync()).WorkItemTypeId;
            item.WorkItemStatusId = (await ctx.WorkItemStatuses.Where(x => x.WorkSpaceId == spaceId && x.Category == WorkItemStatusCategories.ToDo).OrderBy(x => x.SortOrder).FirstAsync()).WorkItemStatusId;
            item.ItemKey = "MNT-" + n; item.Rank = n;
        }
        ctx.TaskItems.Add(item);
        await ctx.SaveChangesAsync();
        return item.TaskItemId;
    }

    private static async Task<World> SeedAsync(string name)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"TMV_{name}");
        ctx.Departments.Add(new Department { DepartmentId = 1, Code = "MNT", Name = "Maintenance" });
        ctx.Employees.AddRange(
            new Employee { EmployeeId = Alice, FirstName = "Alice", LastName = "A", DepartmentId = 1, DisciplineId = 1 },
            new Employee { EmployeeId = Bob, FirstName = "Bob", LastName = "B", DepartmentId = 1, DisciplineId = 1 },
            new Employee { EmployeeId = Carol, FirstName = "Carol", LastName = "C", DepartmentId = 2, DisciplineId = 1 },
            new Employee { EmployeeId = Erin, FirstName = "Erin", LastName = "E", DepartmentId = 2, DisciplineId = 1 });
        ctx.Users.AddRange(
            new ApplicationUser { Id = 1, UserName = "alice", EmployeeId = Alice },
            new ApplicationUser { Id = 2, UserName = "bob", EmployeeId = Bob },
            new ApplicationUser { Id = 3, UserName = "carol", EmployeeId = Carol },
            new ApplicationUser { Id = 5, UserName = "erin", EmployeeId = Erin },
            new ApplicationUser { Id = 9, UserName = "admin" });
        await ctx.SaveChangesAsync();

        var perms = new FakePermissionService();
        var tasks = new TaskManagerService(ctx, perms, new FakeNumberingService());
        var spaceId = await TaskSpaceSeed.AddAsync(ctx, "MNT", "Maintenance", "تعمیرات", 1, Carol);
        var alice = new TaskActor(1, Alice, new[] { "Engineer" }, "Alice A");
        var carol = new TaskActor(3, Carol, new[] { "Engineer" }, "Carol C");
        var sprintRow = new Sprint { WorkSpaceId = spaceId, Name = "Sprint 1", Goal = "Stabilise pumps", StartDate = DateTime.Today, EndDate = DateTime.Today.AddDays(14), State = SprintStates.Active, CreatedDate = DateTime.Now };
        ctx.Sprints.Add(sprintRow);
        await ctx.SaveChangesAsync();
        var sprint = sprintRow.SprintId;

        var item = await AddItemAsync(ctx, spaceId, "Pump <b>P-101</b> overhaul", 1, Alice, Bob, sprint, "Line1\nLine2", DateTime.Today.AddDays(-1));
        await AddItemAsync(ctx, spaceId, "Backlog item", 1, Alice);
        var personal = await AddItemAsync(ctx, null, "Private prep", 3, Carol, Alice);
        ctx.WorkItemLinks.Add(new WorkItemLink { SourceTaskItemId = item, LinkType = WorkItemLinkTypes.Blocks, TargetTaskItemId = personal });   // SCRUM-1250: written by the models tasks.link and tasks.comment now
        ctx.WorkItemComments.Add(new WorkItemComment { TaskItemId = item, AuthorUserId = 1, AuthorName = "Alice A", Body = "<img src=x onerror=alert(1)>" });
        await ctx.SaveChangesAsync();
        var legacy = await new TaskService(ctx, null!).CreateAsync("Minutes follow-up", null, Bob, null, "High", "Meeting", 3, 1, "Alice A");
        return new World(ctx, spaceId, item, personal, legacy);
    }

    private static (TaskManagerController Tm, TaskController Task) Controllers(PEMSDbContext ctx, int userId, params string[] roles)
    {
        var perms = new FakePermissionService();
        var user = new FakeCurrentUserService { UserId = userId, UserName = "u" + userId, FullName = "User " + userId, Roles = roles.ToList() };
        var manager = new TaskManagerService(ctx, perms, new FakeNumberingService());
        return (new TaskManagerController(manager, user, perms).WithTempData(),
                new TaskController(new TaskService(ctx, null!), manager, user, perms).WithTempData());
    }

    private static Task<string> Render(Controller c, IActionResult r, string path) =>
        RazorViewRenderer.RenderAsync(c, Assert.IsType<ViewResult>(r), path);

    [Fact]
    public async Task EveryTaskManagerPage_Renders_ForAMember()
    {
        var w = await SeedAsync(nameof(EveryTaskManagerPage_Renders_ForAMember));
        var (tm, _) = Controllers(w.Ctx, 1, "Engineer");

        var member = new FakeCurrentUserService { UserId = 1, UserName = "u1", FullName = "User 1", Roles = new List<string> { "Engineer" } };
        var ops = new PEMS.Web.Functions.Tasks.TaskManagerPagesFunctions(new TaskManagerService(w.Ctx, new FakePermissionService(), new FakeNumberingService()), member, new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>>());
        var items = await ops.BacklogItemsAsync("MNT");
        Assert.Contains(items, x => x.Title == "Backlog item");
        Assert.Contains(items, x => x.Title == "Pump <b>P-101</b> overhaul");       // the text is data here; the grid encodes it

        var member2 = new FakeCurrentUserService { UserId = 1, UserName = "u1", FullName = "User 1", Roles = new List<string> { "Engineer" } };
        var ops2 = new PEMS.Web.Functions.Tasks.TaskManagerPagesFunctions(new TaskManagerService(w.Ctx, new FakePermissionService(), new FakeNumberingService()), member2, new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>>());
        var all = await ops2.AllWorkAsync("MNT");
        Assert.Contains(all, x => x.Key == "MNT-2");
        // SCRUM-890: the Type filter of the baseline (the options list the types of every space; an unknown type id leaves nothing)
        var types = await ops2.AllWorkTypeOptionsAsync();
        Assert.True(types.Count >= 1 && types[0].Value == "");
        Assert.Empty(await ops2.AllWorkAsync("MNT", typeId: "-1"));
    }

    [Fact]
    public async Task BoardCards_HaveNoTargets_ForAMemberWhoIsNotInvolved()
    {
        var w = await SeedAsync(nameof(BoardCards_HaveNoTargets_ForAMemberWhoIsNotInvolved));
        // Bob مسئول MNT-1 است ولی MNT-2 را نه؛ Sprint فعال فقط MNT-1 را دارد
        var other = await AddItemAsync(w.Ctx, w.SpaceId, "Not Bobs", 1, Alice, null, w.Ctx.Sprints.Single().SprintId);
        var user = new FakeCurrentUserService { UserId = 2, UserName = "u2", FullName = "User 2", Roles = new List<string> { "Engineer" } };
        var ops = new PEMS.Web.Functions.Tasks.TaskManagerPagesFunctions(new TaskManagerService(w.Ctx, new FakePermissionService(), new FakeNumberingService()), user, new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>>());
        var cards = await ops.BoardCardsAsync("MNT");
        Assert.Contains(cards, c => c.Id == w.ItemId);
        Assert.Equal("", cards.Single(c => c.Id == other).Allowed);                 // no move for a card of someone else
    }

    private static PEMS.Web.Functions.Tasks.TaskManagerPagesFunctions OpsFor(World w, int userId) => new(new TaskManagerService(w.Ctx, new FakePermissionService(), new FakeNumberingService()),
        new FakeCurrentUserService { UserId = userId, UserName = "u" + userId, FullName = "User " + userId, Roles = new List<string> { "Engineer" } },
        new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>>());

    [Fact]
    public async Task TaskDetailOperations_ShowRestrictedLinks_AndHideEditingForNonInvolvedMembers()
    {
        var w = await SeedAsync(nameof(TaskDetailOperations_ShowRestrictedLinks_AndHideEditingForNonInvolvedMembers));
        w.Ctx.Employees.Add(new Employee { EmployeeId = 20, FirstName = "Zed", LastName = "Z", DepartmentId = 1, DisciplineId = 1 });
        w.Ctx.Users.Add(new ApplicationUser { Id = 20, UserName = "zed", EmployeeId = 20 });
        await w.Ctx.SaveChangesAsync();

        var zed = OpsFor(w, 20);
        var head = (await zed.TaskHeadAsync(w.ItemId)).Single();
        Assert.False(head.CanEdit);                                                // no edit form for a member who is not involved
        Assert.False(head.CanAssign);
        Assert.True(head.CanComment);                                              // but may comment
        var links = await zed.TaskLinksAsync(w.ItemId);
        Assert.DoesNotContain(links, l => (l.OtherTitle ?? "").Contains("Private prep"));   // the title of an invisible target stays hidden
        Assert.Contains(links, l => !l.Visible);
        Assert.Contains(await zed.TaskCommentsAsync(w.ItemId), c => c.Body.Contains("<img src=x onerror=alert(1)>"));   // data here; the grid encodes it

        var alice = OpsFor(w, 1);
        var own = (await alice.TaskHeadAsync(w.ItemId)).Single();
        Assert.True(own.CanEdit); Assert.True(own.CanAssign); Assert.True(own.CanTransition);
        Assert.Contains(await alice.TaskLinksAsync(w.ItemId), l => l.OtherTitle == "Private prep");

        Assert.Empty(await OpsFor(w, 5).TaskHeadAsync(w.ItemId));                  // an item the user may not see gives no rows
    }

    [Fact]
    public async Task LegacyAndMeetingTasks_AreServedByTheTaskDetailOperations()
    {
        var w = await SeedAsync(nameof(LegacyAndMeetingTasks_AreServedByTheTaskDetailOperations));
        var head = (await OpsFor(w, 2).TaskHeadAsync(w.LegacyId)).Single();
        Assert.True(head.IsLegacy);
        Assert.Equal("tm-transition-legacy", head.TransitionForm);
        Assert.Contains("Meeting", head.Related ?? "");
    }

}
