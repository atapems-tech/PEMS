using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1250 (wave 2, Tasks): a task space with the default scheme (4 statuses, every transition, 5 types) for the tests of the task services. The spaces themselves are
/// set up through the model tasks.work-space now, whose create action seeds the same rows.</summary>
public static class TaskSpaceSeed
{
    public static async Task<int> AddAsync(PEMSDbContext ctx, string key, string name, string? nameFa = null, int? ownerDepartmentId = null, int? leadEmployeeId = null)
    {
        var space = new WorkSpace { Key = key, Name = name, NameFa = nameFa, OwnerDepartmentId = ownerDepartmentId, IsActive = true, CreatedDate = DateTime.Now };
        ctx.WorkSpaces.Add(space);
        await ctx.SaveChangesAsync();
        var spaceId = space.WorkSpaceId;
        var statuses = new[]
        {
            new WorkItemStatus { WorkSpaceId = spaceId, Name = "To Do", NameFa = "برای انجام", Category = WorkItemStatusCategories.ToDo, SortOrder = 1 },
            new WorkItemStatus { WorkSpaceId = spaceId, Name = "In Progress", NameFa = "در حال انجام", Category = WorkItemStatusCategories.InProgress, SortOrder = 2 },
            new WorkItemStatus { WorkSpaceId = spaceId, Name = "In Review", NameFa = "در حال بررسی", Category = WorkItemStatusCategories.InProgress, SortOrder = 3 },
            new WorkItemStatus { WorkSpaceId = spaceId, Name = "Done", NameFa = "انجام‌شده", Category = WorkItemStatusCategories.Done, SortOrder = 4 },
        };
        ctx.WorkItemStatuses.AddRange(statuses);
        ctx.WorkItemTypes.AddRange(
            new WorkItemType { WorkSpaceId = spaceId, Name = "Task", NameFa = "وظیفه", Icon = "bi-check2-square", SortOrder = 1 },
            new WorkItemType { WorkSpaceId = spaceId, Name = "Story", NameFa = "داستان کاربر", Icon = "bi-bookmark", SortOrder = 2 },
            new WorkItemType { WorkSpaceId = spaceId, Name = "Bug", NameFa = "اشکال", Icon = "bi-bug", SortOrder = 3 },
            new WorkItemType { WorkSpaceId = spaceId, Name = "Epic", NameFa = "اپیک", Icon = "bi-lightning", SortOrder = 4 },
            new WorkItemType { WorkSpaceId = spaceId, Name = "Subtask", NameFa = "زیروظیفه", Icon = "bi-diagram-2", IsSubtask = true, SortOrder = 5 });
        if (leadEmployeeId is int lead) ctx.WorkSpaceMembers.Add(new WorkSpaceMember { WorkSpaceId = spaceId, EmployeeId = lead, Role = WorkSpaceMemberRoles.Lead, IsActive = true, CreatedDate = DateTime.Now });
        await ctx.SaveChangesAsync();
        foreach (var from in statuses)
            foreach (var to in statuses.Where(t => t != from))
                ctx.WorkItemStatusTransitions.Add(new WorkItemStatusTransition { WorkSpaceId = spaceId, FromStatusId = from.WorkItemStatusId, ToStatusId = to.WorkItemStatusId });
        await ctx.SaveChangesAsync();
        return spaceId;
    }
}
