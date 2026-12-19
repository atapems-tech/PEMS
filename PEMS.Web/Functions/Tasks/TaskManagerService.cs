using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Persistence.Services.TaskManager;

namespace PEMS.Web.Functions.Tasks;

/// <summary>
/// پیاده‌سازی Task Manager روی TaskItem. همه‌ی تصمیم‌های دسترسی در TaskAccess؛ همه‌ی تغییرات از SaveChanges (AuditLog
/// عمومی هر Insert/Update را با مقدار قبل/بعد ثبت می‌کند) و حذف‌ها نرم‌اند. کلید وظیفه با NumberingService و در همان
/// تراکنش درج ساخته می‌شود (بدون حفره و تکرار).
/// </summary>
public class TaskManagerService : ITaskManagerService
{

    private readonly PEMSDbContext _ctx;
    private readonly IPermissionService _permissions;
    private readonly INumberingService _numbering;
    private readonly INotificationService? _notifications;

    public TaskManagerService(PEMSDbContext ctx, IPermissionService permissions, INumberingService numbering, INotificationService? notifications = null)
    {
        _ctx = ctx;
        _permissions = permissions;
        _numbering = numbering;
        _notifications = notifications;
    }

    private Task<TaskAccess> AccessAsync(TaskActor actor) => TaskAccess.LoadAsync(_ctx, _permissions, actor);

    public async Task<TaskActor> ResolveActorAsync(int? userId, IReadOnlyList<string> roles, string? displayName)
    {
        int? employeeId = null;
        if (userId is int uid)
            employeeId = await _ctx.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        return new TaskActor(userId, employeeId, roles, displayName);
    }

    // ==================================================================================== reads

    public async Task<List<WorkSpaceDto>> GetAccessibleSpacesAsync(TaskActor actor)
    {
        var a = await AccessAsync(actor);
        if (!a.RoleView || a.MemberSpaces.Count == 0) return new List<WorkSpaceDto>();
        var ids = a.MemberSpaces.ToList();
        var spaces = await _ctx.WorkSpaces.AsNoTracking().Where(s => ids.Contains(s.WorkSpaceId) && s.IsActive)
            .OrderBy(s => s.Key)
            .Select(s => new WorkSpaceDto
            {
                Id = s.WorkSpaceId, Key = s.Key, Name = s.Name, NameFa = s.NameFa, Description = s.Description,
                OwnerDepartmentId = s.OwnerDepartmentId, OwnerDepartmentName = s.OwnerDepartment != null ? s.OwnerDepartment.Name : null,
                IsActive = s.IsActive,
                MemberCount = s.Members.Count(m => m.IsActive),
                OpenItemCount = _ctx.TaskItems.Count(t => t.WorkSpaceId == s.WorkSpaceId && t.IsActive && t.Status != TaskItemStatuses.Completed && t.Status != TaskItemStatuses.Cancelled)
            }).ToListAsync();
        foreach (var s in spaces) { s.IsMember = true; s.IsLead = a.LeadSpaces.Contains(s.Id); }
        return spaces;
    }

    public async Task<WorkSpaceViewDto?> GetSpaceViewAsync(string key, TaskActor actor)
    {
        var a = await AccessAsync(actor);
        return await BuildSpaceViewAsync(key, a);
    }

    private async Task<WorkSpaceViewDto?> BuildSpaceViewAsync(string key, TaskAccess a)
    {
        if (!a.RoleView || string.IsNullOrWhiteSpace(key)) return null;
        var space = await _ctx.WorkSpaces.AsNoTracking().Include(s => s.OwnerDepartment)
            .FirstOrDefaultAsync(s => s.Key == key && s.IsActive);
        if (space == null || !a.MemberSpaces.Contains(space.WorkSpaceId)) return null;

        var statuses = await _ctx.WorkItemStatuses.AsNoTracking().Where(s => s.WorkSpaceId == space.WorkSpaceId && s.IsActive)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.WorkItemStatusId)
            .Select(s => new WorkItemStatusDto { Id = s.WorkItemStatusId, Name = s.Name, NameFa = s.NameFa, Category = s.Category, SortOrder = s.SortOrder })
            .ToListAsync();
        var types = await _ctx.WorkItemTypes.AsNoTracking().Where(t => t.WorkSpaceId == space.WorkSpaceId && t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.WorkItemTypeId)
            .Select(t => new WorkItemTypeDto { Id = t.WorkItemTypeId, Name = t.Name, NameFa = t.NameFa, Icon = t.Icon, IsSubtask = t.IsSubtask })
            .ToListAsync();
        var transitions = await _ctx.WorkItemStatusTransitions.AsNoTracking().Where(t => t.WorkSpaceId == space.WorkSpaceId)
            .Select(t => new { t.FromStatusId, t.ToStatusId }).ToListAsync();

        return new WorkSpaceViewDto
        {
            Space = new WorkSpaceDto
            {
                Id = space.WorkSpaceId, Key = space.Key, Name = space.Name, NameFa = space.NameFa, Description = space.Description,
                OwnerDepartmentId = space.OwnerDepartmentId, OwnerDepartmentName = space.OwnerDepartment?.Name, IsActive = space.IsActive,
                IsMember = true, IsLead = a.IsLeadOf(space.WorkSpaceId)
            },
            Statuses = statuses,
            Types = types,
            Sprints = await SprintsAsync(space.WorkSpaceId, includeClosed: false),
            Transitions = transitions.GroupBy(t => t.FromStatusId).ToDictionary(g => g.Key, g => g.Select(x => x.ToStatusId).ToList()),
            CanCreate = a.CanCreateIn(space.WorkSpaceId),
            CanManageSprints = a.CanRank(space.WorkSpaceId),
            CanRank = a.CanRank(space.WorkSpaceId)
        };
    }

    private async Task<List<SprintDto>> SprintsAsync(int workSpaceId, bool includeClosed)
    {
        var sprints = await _ctx.Sprints.AsNoTracking()
            .Where(s => s.WorkSpaceId == workSpaceId && (includeClosed || s.State != SprintStates.Closed))
            .OrderBy(s => s.State == SprintStates.Active ? 0 : 1).ThenBy(s => s.StartDate ?? DateTime.MaxValue).ThenBy(s => s.SprintId)
            .ToListAsync();
        var ids = sprints.Select(s => s.SprintId).ToList();
        var counts = await _ctx.TaskItems.AsNoTracking().Where(t => t.SprintId != null && ids.Contains(t.SprintId.Value) && t.IsActive)
            .GroupBy(t => new { t.SprintId, t.Status })
            .Select(g => new { g.Key.SprintId, g.Key.Status, N = g.Count() }).ToListAsync();
        return sprints.Select(s => new SprintDto
        {
            Id = s.SprintId, Name = s.Name, Goal = s.Goal, StartDate = s.StartDate, EndDate = s.EndDate, State = s.State,
            ToDoCount = counts.Where(c => c.SprintId == s.SprintId && c.Status == TaskItemStatuses.Open).Sum(c => c.N),
            InProgressCount = counts.Where(c => c.SprintId == s.SprintId && c.Status == TaskItemStatuses.InProgress).Sum(c => c.N),
            DoneCount = counts.Where(c => c.SprintId == s.SprintId && TaskItemStatuses.IsClosed(c.Status)).Sum(c => c.N),
        }).ToList();
    }

    public async Task<BacklogDto?> GetBacklogAsync(string key, TaskActor actor)
    {
        var a = await AccessAsync(actor);
        var view = await BuildSpaceViewAsync(key, a);
        if (view == null) return null;
        var spaceId = view.Space.Id;

        var items = await Project(a.Visible(_ctx.TaskItems.AsNoTracking(), _ctx)
                .Where(t => t.WorkSpaceId == spaceId && t.IsActive))
            .OrderBy(t => t.Rank).ThenBy(t => t.Id).ToListAsync();
        Finish(items, a);

        var result = new BacklogDto { View = view };
        foreach (var sprint in view.Sprints)
            result.SprintPanels.Add((sprint, items.Where(i => i.SprintId == sprint.Id).ToList()));
        // Backlog: بدون Sprint و هنوز تمام‌نشده
        result.BacklogItems = items.Where(i => i.SprintId == null && i.StatusCategory != WorkItemStatusCategories.Done).ToList();
        return result;
    }

    public async Task<BoardDto?> GetBoardAsync(string key, TaskActor actor)
    {
        var a = await AccessAsync(actor);
        var view = await BuildSpaceViewAsync(key, a);
        if (view == null) return null;
        var spaceId = view.Space.Id;
        var active = view.Sprints.FirstOrDefault(s => s.State == SprintStates.Active);

        // با Sprint فعال فقط موارد همان Sprint (Scrum)؛ بدون Sprint فعال همه‌ی موارد فعال فضا (حالت Kanban برای واحدهای بدون Sprint)
        var q = a.Visible(_ctx.TaskItems.AsNoTracking(), _ctx).Where(t => t.WorkSpaceId == spaceId && t.IsActive);
        if (active != null) q = q.Where(t => t.SprintId == active.Id);
        var items = await Project(q).OrderBy(t => t.Rank).ThenBy(t => t.Id).ToListAsync();
        Finish(items, a);

        return new BoardDto
        {
            View = view,
            ActiveSprint = active,
            Columns = view.Statuses.Select(s => new BoardColumnDto { Status = s, Items = items.Where(i => i.StatusId == s.Id).ToList() }).ToList()
        };
    }

    public async Task<PagedResult<WorkItemListItemDto>> QueryAsync(WorkItemQuery query, TaskActor actor)
    {
        var a = await AccessAsync(actor);
        var q = a.Visible(_ctx.TaskItems.AsNoTracking(), _ctx);

        if (!query.IncludeArchived) q = q.Where(t => t.IsActive);
        if (query.WorkSpaceId.HasValue) q = q.Where(t => t.WorkSpaceId == query.WorkSpaceId);
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var text = query.Text.Trim();
            q = q.Where(t => t.Title.Contains(text) || (t.ItemKey != null && t.ItemKey.Contains(text)) || (t.Description != null && t.Description.Contains(text)));
        }
        if (query.Assignee == "me") q = q.Where(t => t.AssignedToEmployeeId == (actor.EmployeeId ?? -1));
        else if (query.Assignee == "unassigned") q = q.Where(t => t.AssignedToEmployeeId == null);
        else if (int.TryParse(query.Assignee, out var assigneeId)) q = q.Where(t => t.AssignedToEmployeeId == assigneeId);

        q = query.StatusCategory switch
        {
            WorkItemStatusCategories.ToDo => q.Where(t => t.Status == TaskItemStatuses.Open),
            WorkItemStatusCategories.InProgress => q.Where(t => t.Status == TaskItemStatuses.InProgress),
            WorkItemStatusCategories.Done => q.Where(t => t.Status == TaskItemStatuses.Completed || t.Status == TaskItemStatuses.Cancelled),
            "NotDone" => q.Where(t => t.Status != TaskItemStatuses.Completed && t.Status != TaskItemStatuses.Cancelled),
            _ => q
        };
        if (!string.IsNullOrWhiteSpace(query.Priority) && TaskItemPriorities.All.Contains(query.Priority)) q = q.Where(t => t.Priority == query.Priority);
        if (query.TypeId.HasValue) q = q.Where(t => t.WorkItemTypeId == query.TypeId);
        if (query.SprintId == 0) q = q.Where(t => t.SprintId == null);
        else if (query.SprintId.HasValue) q = q.Where(t => t.SprintId == query.SprintId);

        var total = await q.CountAsync();
        var page = query.Page < 1 ? 1 : query.Page;
        var size = DataGridPageSize.Normalize(query.PageSize);
        var projected = Project(q);
        var sorted = (query.Sort ?? "updated") switch
        {
            "rank" => query.Descending ? projected.OrderByDescending(t => t.Rank) : projected.OrderBy(t => t.Rank),
            "due" => query.Descending ? projected.OrderByDescending(t => t.DueDate) : projected.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate),
            "priority" => query.Descending
                ? projected.OrderBy(t => t.Priority == "Urgent" ? 0 : t.Priority == "High" ? 1 : t.Priority == "Normal" ? 2 : 3)
                : projected.OrderByDescending(t => t.Priority == "Urgent" ? 0 : t.Priority == "High" ? 1 : t.Priority == "Normal" ? 2 : 3),
            "created" => query.Descending ? projected.OrderByDescending(t => t.CreatedDate) : projected.OrderBy(t => t.CreatedDate),
            "key" => query.Descending ? projected.OrderByDescending(t => t.Key) : projected.OrderBy(t => t.Key),
            _ => projected.OrderByDescending(t => t.ModifiedDate ?? t.CreatedDate)
        };
        var items = await ((IOrderedQueryable<WorkItemListItemDto>)sorted).ThenBy(t => t.Id).Skip((page - 1) * size).Take(size).ToListAsync();
        Finish(items, a);
        return new PagedResult<WorkItemListItemDto> { Items = items, Page = page, PageSize = size, TotalCount = total };
    }

    private IQueryable<WorkItemListItemDto> Project(IQueryable<TaskItem> q) => q.Select(t => new WorkItemListItemDto
    {
        Id = t.TaskItemId,
        Key = t.ItemKey,
        Title = t.Title,
        WorkSpaceId = t.WorkSpaceId,
        WorkSpaceKey = t.WorkSpace != null ? t.WorkSpace.Key : null,
        TypeId = t.WorkItemTypeId,
        TypeName = t.WorkItemType != null ? t.WorkItemType.Name : null,
        TypeNameFa = t.WorkItemType != null ? t.WorkItemType.NameFa : null,
        TypeIcon = t.WorkItemType != null ? t.WorkItemType.Icon : null,
        StatusId = t.WorkItemStatusId,
        Status = t.Status,
        StatusName = t.WorkItemStatus != null ? t.WorkItemStatus.Name : null,
        StatusNameFa = t.WorkItemStatus != null ? t.WorkItemStatus.NameFa : null,
        StatusCategory = t.WorkItemStatus != null ? t.WorkItemStatus.Category : "",
        Priority = t.Priority,
        AssigneeEmployeeId = t.AssignedToEmployeeId,
        AssigneeName = t.AssignedToEmployee != null ? t.AssignedToEmployee.FirstName + " " + t.AssignedToEmployee.LastName : null,
        ReporterName = t.ReporterEmployee != null ? t.ReporterEmployee.FirstName + " " + t.ReporterEmployee.LastName : t.AssignedByName,
        DueDate = t.DueDate,
        StartDate = t.StartDate,
        SprintId = t.SprintId,
        StoryPoints = t.StoryPoints,
        Rank = t.Rank,
        ParentId = t.ParentTaskItemId,
        ParentKey = t.ParentTaskItem != null ? t.ParentTaskItem.ItemKey : null,
        IsActive = t.IsActive,
        CreatedDate = t.CreatedDate,
        ModifiedDate = t.ModifiedDate,
        RowVersion = t.RowVersion != null ? Convert.ToBase64String(t.RowVersion) : null,
        ReporterEmployeeId = t.ReporterEmployeeId,
        AssignedByUserId = t.AssignedByApplicationUserId
    });

    private static void Finish(IEnumerable<WorkItemListItemDto> items, TaskAccess? access = null)
    {
        foreach (var i in items)
        {
            if (access != null) i.CanTransition = access.CanTransition(i);
            if (string.IsNullOrEmpty(i.StatusCategory))
                i.StatusCategory = i.Status switch
                {
                    TaskItemStatuses.InProgress => WorkItemStatusCategories.InProgress,
                    TaskItemStatuses.Completed or TaskItemStatuses.Cancelled => WorkItemStatusCategories.Done,
                    _ => WorkItemStatusCategories.ToDo
                };
            i.IsOverdue = i.DueDate.HasValue && i.DueDate.Value.Date < DateTime.Today && i.StatusCategory != WorkItemStatusCategories.Done && i.IsActive;
        }
    }

    public async Task<WorkItemDetailDto?> GetDetailAsync(int id, TaskActor actor)
    {
        var a = await AccessAsync(actor);
        var t = await _ctx.TaskItems.AsNoTracking().FirstOrDefaultAsync(x => x.TaskItemId == id);
        if (t == null || !a.CanView(t)) return null;

        var item = await Project(_ctx.TaskItems.AsNoTracking().Where(x => x.TaskItemId == id)).SingleAsync();
        Finish(new[] { item }, a);

        var detail = new WorkItemDetailDto
        {
            Item = item,
            Description = t.Description,
            AssignedByName = t.AssignedByName,
            ReporterEmployeeId = t.ReporterEmployeeId,
            CompletedDate = t.CompletedDate,
            CompletionNote = t.CompletionNote,
            RelatedType = t.RelatedType,
            RelatedId = t.RelatedId,
            IsLegacy = t.WorkSpaceId == null,
            CanEdit = a.CanEdit(t),
            CanTransition = a.CanTransition(t),
            CanAssign = a.CanAssign(t),
            CanComment = a.CanComment(t),
            CanArchive = a.CanArchive(t),
            CanLink = a.CanEdit(t),
            IsWatching = a.IsWatching(t.TaskItemId)
        };

        if (t.WorkSpaceId is int spaceId)
        {
            var space = await _ctx.WorkSpaces.AsNoTracking().FirstAsync(s => s.WorkSpaceId == spaceId);
            detail.WorkSpaceName = space.Name;
            detail.WorkSpaceNameFa = space.NameFa;
            detail.Types = await _ctx.WorkItemTypes.AsNoTracking().Where(x => x.WorkSpaceId == spaceId && x.IsActive).OrderBy(x => x.SortOrder)
                .Select(x => new WorkItemTypeDto { Id = x.WorkItemTypeId, Name = x.Name, NameFa = x.NameFa, Icon = x.Icon, IsSubtask = x.IsSubtask }).ToListAsync();
            detail.OpenSprints = await SprintsAsync(spaceId, includeClosed: false);
            if (t.SprintId is int sprintId)
                detail.SprintName = await _ctx.Sprints.AsNoTracking().Where(s => s.SprintId == sprintId).Select(s => s.Name).FirstOrDefaultAsync();

            var allowedTo = await _ctx.WorkItemStatusTransitions.AsNoTracking()
                .Where(x => x.WorkSpaceId == spaceId && x.FromStatusId == t.WorkItemStatusId)
                .Select(x => x.ToStatusId).ToListAsync();
            detail.AllowedTransitions = await _ctx.WorkItemStatuses.AsNoTracking()
                .Where(s => s.WorkSpaceId == spaceId && s.IsActive && allowedTo.Contains(s.WorkItemStatusId))
                .OrderBy(s => s.SortOrder)
                .Select(s => new WorkItemStatusOptionDto { StatusId = s.WorkItemStatusId, Value = s.WorkItemStatusId.ToString(), Name = s.Name, NameFa = s.NameFa, Category = s.Category })
                .ToListAsync();
        }
        else
        {
            detail.AllowedTransitions = (TaskItemStatuses.Transitions.TryGetValue(t.Status, out var targets) ? targets : Array.Empty<string>())
                .Select(s => new WorkItemStatusOptionDto { Value = s, Name = s, Category = s switch
                {
                    TaskItemStatuses.InProgress => WorkItemStatusCategories.InProgress,
                    TaskItemStatuses.Completed or TaskItemStatuses.Cancelled => WorkItemStatusCategories.Done,
                    _ => WorkItemStatusCategories.ToDo
                } }).ToList();
        }

        if (t.ParentTaskItemId is int parentId)
        {
            var parent = await _ctx.TaskItems.AsNoTracking().FirstOrDefaultAsync(x => x.TaskItemId == parentId);
            if (parent != null && a.CanView(parent)) detail.ParentTitle = parent.Title;
            else { detail.Item.ParentKey = null; }   // مورد محدود: کلید و عنوان والد نمایش داده نمی‌شود
        }

        var subtasks = await Project(a.Visible(_ctx.TaskItems.AsNoTracking(), _ctx).Where(x => x.ParentTaskItemId == id && x.IsActive))
            .OrderBy(x => x.Rank).ThenBy(x => x.Id).ToListAsync();
        Finish(subtasks, a);
        detail.Subtasks = subtasks;

        var links = await _ctx.WorkItemLinks.AsNoTracking()
            .Where(l => l.SourceTaskItemId == id || l.TargetTaskItemId == id)
            .Select(l => new { l.WorkItemLinkId, l.LinkType, l.SourceTaskItemId, l.TargetTaskItemId }).ToListAsync();
        var otherIds = links.Select(l => l.SourceTaskItemId == id ? l.TargetTaskItemId : l.SourceTaskItemId).Distinct().ToList();
        var others = await _ctx.TaskItems.AsNoTracking().Where(x => otherIds.Contains(x.TaskItemId)).ToListAsync();
        foreach (var l in links)
        {
            var otherId = l.SourceTaskItemId == id ? l.TargetTaskItemId : l.SourceTaskItemId;
            var other = others.FirstOrDefault(o => o.TaskItemId == otherId);
            var visible = other != null && a.CanView(other);
            detail.Links.Add(new WorkItemLinkDto
            {
                Id = l.WorkItemLinkId, LinkType = l.LinkType, Outward = l.SourceTaskItemId == id, OtherId = visible ? otherId : 0,
                OtherVisible = visible, OtherKey = visible ? other!.ItemKey : null, OtherTitle = visible ? other!.Title : null,
                OtherStatusCategory = visible ? (other!.Status == TaskItemStatuses.InProgress ? WorkItemStatusCategories.InProgress
                    : TaskItemStatuses.IsClosed(other.Status) ? WorkItemStatusCategories.Done : WorkItemStatusCategories.ToDo) : null,
                CanRemove = a.CanEdit(t)
            });
        }

        detail.Comments = await _ctx.WorkItemComments.AsNoTracking().Where(c => c.TaskItemId == id)
            .OrderByDescending(c => c.CreatedDate).ThenByDescending(c => c.WorkItemCommentId)
            .Select(c => new WorkItemCommentDto
            {
                Id = c.WorkItemCommentId, AuthorName = c.AuthorName ?? "", Body = c.IsDeleted ? "" : c.Body, CreatedDate = c.CreatedDate,
                IsDeleted = c.IsDeleted, CanDelete = !c.IsDeleted && actor.UserId != null && c.AuthorUserId == actor.UserId
            }).ToListAsync();

        detail.Watchers = await _ctx.WorkItemWatchers.AsNoTracking().Where(w => w.TaskItemId == id)
            .OrderBy(w => w.Employee!.FirstName).Select(w => w.Employee!.FirstName + " " + w.Employee.LastName).ToListAsync();
        return detail;
    }

    public async Task<List<WorkItemHistoryEntryDto>?> GetHistoryAsync(int id, TaskActor actor)
    {
        var a = await AccessAsync(actor);
        var t = await _ctx.TaskItems.AsNoTracking().FirstOrDefaultAsync(x => x.TaskItemId == id);
        if (t == null || !a.CanView(t)) return null;
        var key = id.ToString();
        return await _ctx.AuditLogs.AsNoTracking()
            .Where(l => l.EntityName == nameof(TaskItem) && l.EntityKeyValue == key)
            .OrderByDescending(l => l.Timestamp).ThenByDescending(l => l.AuditLogId)
            .Take(200)
            .Select(l => new WorkItemHistoryEntryDto { Timestamp = l.Timestamp, UserName = l.UserName, Action = l.Action, Changes = l.ChangedFieldsSummary })
            .ToListAsync();
    }

    public async Task<AssigneeResolutionDto> GetEligibleAssigneesAsync(int? workSpaceId, TaskActor actor)
    {
        if (workSpaceId == null)
        {
            var all = await _ctx.Employees.AsNoTracking().Where(e => e.IsActive)
                .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ThenBy(e => e.EmployeeId)
                .Select(e => new EligibleAssigneeDto { EmployeeId = e.EmployeeId, Name = e.FirstName + " " + e.LastName }).ToListAsync();
            return new AssigneeResolutionDto { State = all.Count == 0 ? "NO_ELIGIBLE_ACTOR" : "RESOLVED", Candidates = all };
        }

        var space = await _ctx.WorkSpaces.AsNoTracking().FirstOrDefaultAsync(s => s.WorkSpaceId == workSpaceId && s.IsActive);
        if (space == null) return new AssigneeResolutionDto { State = "NO_CONFIGURATION" };
        var hasMembers = await _ctx.WorkSpaceMembers.AnyAsync(m => m.WorkSpaceId == space.WorkSpaceId && m.IsActive);
        if (space.OwnerDepartmentId == null && !hasMembers) return new AssigneeResolutionDto { State = "NO_CONFIGURATION" };

        var ids = await EligibleEmployeeIdsQuery(space).ToListAsync();
        var candidates = await _ctx.Employees.AsNoTracking().Where(e => ids.Contains(e.EmployeeId))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ThenBy(e => e.EmployeeId)
            .Select(e => new EligibleAssigneeDto { EmployeeId = e.EmployeeId, Name = e.FirstName + " " + e.LastName }).ToListAsync();
        return new AssigneeResolutionDto { State = candidates.Count == 0 ? "NO_ELIGIBLE_ACTOR" : "RESOLVED", Candidates = candidates };
    }

    /// <summary>کارمندان فعالِ عضو صریح فعال یا کارمندان فعالِ واحد مالک فضا. هیچ جایگزین/پیش‌فرض دیگری.</summary>
    private IQueryable<int> EligibleEmployeeIdsQuery(WorkSpace space)
    {
        var spaceId = space.WorkSpaceId;
        var dept = space.OwnerDepartmentId;
        return _ctx.Employees.Where(e => e.IsActive &&
                ((dept != null && e.DepartmentId == dept) ||
                 _ctx.WorkSpaceMembers.Any(m => m.WorkSpaceId == spaceId && m.IsActive && m.EmployeeId == e.EmployeeId)))
            .Select(e => e.EmployeeId);
    }
}
