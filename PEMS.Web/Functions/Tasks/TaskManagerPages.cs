using PEMS.Web.Security;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Tasks;

/// <summary>SCRUM-831: the task manager start page as read operations over the same service as TaskManagerController.Index (see <c>ITaskManagerPagesOperations</c> (removed, SCRUM-1324)).</summary>
public sealed class TaskManagerPagesFunctions(ITaskManagerService tasks, IWorkSpaceService spaces, ICurrentUserService currentUser, IStringLocalizer<SharedResource> localizer)
{
    private Task<PEMS.Application.DTOs.TaskActor> ActorAsync() => tasks.ResolveActorAsync(currentUser.UserId, currentUser.Roles, currentUser.FullName);

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "Head", "Task.View")]
    public async Task<List<TaskManagerHeadRow>> HeadAsync()
    {
        var actor = await ActorAsync();
        return [new TaskManagerHeadRow(1, actor.IsSystemAdmin, actor.EmployeeId == null ? localizer["Tm_NoEmployeeLink"].Value : null)];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "Spaces", "Task.View")]
    public async Task<List<TaskSpaceRow>> SpacesAsync()
        => (await tasks.GetAccessibleSpacesAsync(await ActorAsync())).Select(s => new TaskSpaceRow(s.Id, s.Key, TaskManagerUi.Name(s.Name, s.NameFa), s.OwnerDepartmentName, s.IsLead ? localizer["Tm_Role_Lead"].Value : null, s.OpenItemCount, s.MemberCount)).ToList();

    private async Task<string?> KeyOfAsync(int spaceId) => (await tasks.GetAccessibleSpacesAsync(await ActorAsync())).FirstOrDefault(x => x.Id == spaceId)?.Key;

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "BoardHead", "Task.View")]
    public async Task<List<TaskBoardHeadRow>> BoardHeadAsync(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return [];
        var board = await tasks.GetBoardAsync(key, await ActorAsync());
        if (board == null) return [];
        var sp = board.ActiveSprint;
        var sprint = sp == null ? localizer["Tm_BoardNoSprint"].Value
            : sp.Name + " - " + TaskManagerUi.Date(sp.StartDate) + " - " + TaskManagerUi.Date(sp.EndDate) + (string.IsNullOrWhiteSpace(sp.Goal) ? "" : " - " + sp.Goal);
        var space = board.View.Space;
        return [new TaskBoardHeadRow(space.Id, space.Key, TaskManagerUi.Name(space.Name, space.NameFa), space.IsLead ? localizer["Tm_Role_Lead"].Value : null, space.Description, sprint, localizer["Tm_BoardHint"].Value, board.View.CanCreate)];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "BoardGroups", "Task.View")]
    public async Task<List<TaskBoardGroupRow>> BoardGroupsAsync(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return [];
        var board = await tasks.GetBoardAsync(key, await ActorAsync());
        return board?.Columns.Select(c => new TaskBoardGroupRow(c.Status.Id.ToString(), TaskManagerUi.Name(c.Status.Name, c.Status.NameFa), TaskManagerUi.CategoryBadge(c.Status.Category))).ToList() ?? [];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "BoardCards", "Task.View")]
    public async Task<List<TaskBoardCardRow>> BoardCardsAsync(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return [];
        var board = await tasks.GetBoardAsync(key, await ActorAsync());
        if (board == null) return [];
        var rows = new List<TaskBoardCardRow>();
        foreach (var col in board.Columns)
        {
            var targets = board.View.Transitions.TryGetValue(col.Status.Id, out var t) ? t : new List<int>();
            foreach (var i in col.Items)
            {
                var sub = string.Join(" - ", new[] { i.AssigneeName ?? localizer["Tm_Unassigned"].Value, i.StoryPoints?.ToString("0.#"), i.DueDate == null ? null : TaskManagerUi.Date(i.DueDate) + (i.IsOverdue ? " (" + localizer["Overdue"].Value + ")" : "") }.Where(x => !string.IsNullOrEmpty(x)));
                rows.Add(new TaskBoardCardRow(i.Id, (i.Key == null ? "" : i.Key + " ") + i.Title, sub, TaskManagerUi.Priority(localizer, i.Priority), col.Status.Id.ToString(), i.CanTransition ? string.Join(",", targets) : "", i.RowVersion));
            }
        }
        return rows;
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TypeOptions", "Task.Create")]
    public async Task<List<TaskChoice>> TypeOptionsAsync(int id)
    {
        var key = await KeyOfAsync(id);
        var view = key == null ? null : await tasks.GetSpaceViewAsync(key, await ActorAsync());
        return view?.Types.Where(x => x.IsActive).Select(x => new TaskChoice(x.Id.ToString(), TaskManagerUi.Name(x.Name, x.NameFa))).ToList() ?? [];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AssigneeOptions", "Task.Create")]
    public async Task<List<TaskChoice>> AssigneeOptionsAsync(int id)
        => [new TaskChoice("", localizer["Tm_Unassigned"].Value), .. (await tasks.GetEligibleAssigneesAsync(id, await ActorAsync())).Candidates.Select(e => new TaskChoice(e.EmployeeId.ToString(), e.Name))];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "SprintOptions", "Task.Create")]
    public async Task<List<TaskChoice>> SprintOptionsAsync(int id)
    {
        var key = await KeyOfAsync(id);
        var view = key == null ? null : await tasks.GetSpaceViewAsync(key, await ActorAsync());
        return [new TaskChoice("", localizer["Tm_Backlog"].Value), .. view?.Sprints.Select(s => new TaskChoice(s.Id.ToString(), s.Name)) ?? []];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "BacklogHead", "Task.View")]
    public async Task<List<TaskBacklogHeadRow>> BacklogHeadAsync(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return [];
        var view = await tasks.GetSpaceViewAsync(key, await ActorAsync());
        if (view == null) return [];
        var space = view.Space;
        return [new TaskBacklogHeadRow(space.Id, space.Key, TaskManagerUi.Name(space.Name, space.NameFa), space.IsLead ? localizer["Tm_Role_Lead"].Value : null, space.Description, localizer["Tm_BulkHint"].Value, view.CanCreate, view.CanManageSprints, view.CanRank)];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "BacklogSprints", "Task.View")]
    public async Task<List<TaskSprintRow>> BacklogSprintsAsync(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return [];
        var backlog = await tasks.GetBacklogAsync(key, await ActorAsync());
        if (backlog == null) return [];
        var hasActive = backlog.View.Sprints.Any(s => s.State == SprintStates.Active);
        return backlog.SprintPanels.Select(p =>
        {
            var sp = p.Sprint;
            var active = sp.State == SprintStates.Active;
            var period = (TaskManagerUi.Date(sp.StartDate) + (sp.StartDate != null || sp.EndDate != null ? " - " : "") + TaskManagerUi.Date(sp.EndDate)).Trim();
            return new TaskSprintRow(sp.Id, sp.Name, localizer["Tm_SprintState_" + sp.State].Value, sp.State, period, localizer["Tm_SprintCounts", sp.ToDoCount, sp.InProgressCount, sp.DoneCount].Value, sp.Goal,
                backlog.View.CanManageSprints && !active && !hasActive, backlog.View.CanManageSprints && active, backlog.View.CanManageSprints);
        }).ToList();
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "BacklogItems", "Task.View")]
    public async Task<List<TaskBacklogItemRow>> BacklogItemsAsync(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return [];
        var backlog = await tasks.GetBacklogAsync(key, await ActorAsync());
        if (backlog == null) return [];
        var canRank = backlog.View.CanRank;
        TaskBacklogItemRow Row(WorkItemListItemDto i, string sprint) => new(i.Id, i.Key ?? "#" + i.Id, i.Title, i.TypeName == null ? null : TaskManagerUi.Name(i.TypeName, i.TypeNameFa), TaskManagerUi.StatusLabel(localizer, i),
            TaskManagerUi.Priority(localizer, i.Priority), i.AssigneeName ?? localizer["Tm_Unassigned"].Value, i.DueDate, i.IsOverdue, i.StoryPoints, sprint, i.SprintId ?? 0, canRank, !i.IsActive);
        return backlog.SprintPanels.SelectMany(p => p.Items.Select(i => Row(i, p.Sprint.Name))).Concat(backlog.BacklogItems.Select(i => Row(i, localizer["Tm_Backlog"].Value))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "StatusOptionsByKey", "Task.View")]
    public async Task<List<TaskChoice>> StatusOptionsByKeyAsync(string? key = null)
    {
        var view = string.IsNullOrWhiteSpace(key) ? null : await tasks.GetSpaceViewAsync(key, await ActorAsync());
        return view?.Statuses.Select(s => new TaskChoice(s.Id.ToString(), TaskManagerUi.Name(s.Name, s.NameFa))).ToList() ?? [];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AssigneeOptionsByKey", "Task.View")]
    public async Task<List<TaskChoice>> AssigneeOptionsByKeyAsync(string? key = null)
    {
        var actor = await ActorAsync();
        var view = string.IsNullOrWhiteSpace(key) ? null : await tasks.GetSpaceViewAsync(key, actor);
        if (view == null) return [];
        return [new TaskChoice("", localizer["Tm_Unassigned"].Value), .. (await tasks.GetEligibleAssigneesAsync(view.Space.Id, actor)).Candidates.Select(e => new TaskChoice(e.EmployeeId.ToString(), e.Name))];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "SprintOptionsByKey", "Task.View")]
    public async Task<List<TaskChoice>> SprintOptionsByKeyAsync(string? key = null)
    {
        var view = string.IsNullOrWhiteSpace(key) ? null : await tasks.GetSpaceViewAsync(key, await ActorAsync());
        return view == null ? [] : [new TaskChoice("0", localizer["Tm_Backlog"].Value), .. view.Sprints.Select(s => new TaskChoice(s.Id.ToString(), s.Name))];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "FutureSprintOptions", "Task.View")]
    public async Task<List<TaskChoice>> FutureSprintOptionsAsync(string? key = null)
    {
        var view = string.IsNullOrWhiteSpace(key) ? null : await tasks.GetSpaceViewAsync(key, await ActorAsync());
        return view == null ? [] : [new TaskChoice("0", localizer["Tm_Backlog"].Value), .. view.Sprints.Where(s => s.State == SprintStates.Future).Select(s => new TaskChoice(s.Id.ToString(), s.Name))];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AllWork", "Task.View")]
    public async Task<List<TaskWorkRow>> AllWorkAsync(string? spaceKey = null, string? text = null, string? assignee = null, string? statusCategory = null, string? priority = null, string? includeArchived = null, string? typeId = null)
    {
        var actor = await ActorAsync();
        int? spaceId = null;
        if (!string.IsNullOrWhiteSpace(spaceKey)) spaceId = (await tasks.GetAccessibleSpacesAsync(actor)).FirstOrDefault(x => string.Equals(x.Key, spaceKey, StringComparison.OrdinalIgnoreCase))?.Id;
        if (!string.IsNullOrWhiteSpace(spaceKey) && spaceId == null) return [];
        var query = new WorkItemQuery
        {
            WorkSpaceId = spaceId, Text = string.IsNullOrWhiteSpace(text) ? null : text, Assignee = string.IsNullOrWhiteSpace(assignee) ? null : assignee, StatusCategory = string.IsNullOrWhiteSpace(statusCategory) ? null : statusCategory,
            Priority = string.IsNullOrWhiteSpace(priority) ? null : priority, IncludeArchived = string.Equals(includeArchived, "true", StringComparison.OrdinalIgnoreCase), TypeId = int.TryParse(typeId, out var type) ? type : null, Page = 1, PageSize = 500
        };
        var result = await tasks.QueryAsync(query, actor);
        return result.Items.Select(i => new TaskWorkRow(i.Id, i.Key ?? "#" + i.Id, i.WorkSpaceKey ?? localizer["Tm_Personal"].Value, i.Title, i.TypeName == null ? null : TaskManagerUi.Name(i.TypeName, i.TypeNameFa), TaskManagerUi.StatusLabel(localizer, i),
            TaskManagerUi.Priority(localizer, i.Priority), i.AssigneeName ?? localizer["Tm_Unassigned"].Value, i.DueDate, i.IsOverdue, i.StoryPoints, !i.IsActive)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AllWorkTypeOptions", "Task.View")]
    public async Task<List<TaskChoice>> AllWorkTypeOptionsAsync()
    {
        var actor = await ActorAsync();
        var list = new List<TaskChoice> { new("", localizer["Tm_Any"].Value) };
        foreach (var space in await tasks.GetAccessibleSpacesAsync(actor))
        {
            var view = await tasks.GetSpaceViewAsync(space.Key, actor);
            if (view != null) list.AddRange(view.Types.Where(x => x.IsActive).Select(x => new TaskChoice(x.Id.ToString(), space.Key + " - " + TaskManagerUi.Name(x.Name, x.NameFa))));
        }
        return list;
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "SpaceOptions", "Task.View")]
    public async Task<List<TaskChoice>> SpaceOptionsAsync()
        => [new TaskChoice("", localizer["Tm_Any"].Value), .. (await tasks.GetAccessibleSpacesAsync(await ActorAsync())).Select(s => new TaskChoice(s.Key, s.Key + " - " + TaskManagerUi.Name(s.Name, s.NameFa)))];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AllWorkAssigneeOptions", "Task.View")]
    public async Task<List<TaskChoice>> AllWorkAssigneeOptionsAsync()
        => [new TaskChoice("", localizer["Tm_Any"].Value), new TaskChoice("me", localizer["Tm_Me"].Value), new TaskChoice("unassigned", localizer["Tm_Unassigned"].Value),
            .. (await tasks.GetEligibleAssigneesAsync(null, await ActorAsync())).Candidates.Select(e => new TaskChoice(e.EmployeeId.ToString(), e.Name))];

    // the admin pages: system administrators only (the old controller answered Forbid)
    private async Task<TaskActor> AdminActorAsync()
    {
        var actor = await ActorAsync();
        if (!actor.IsSystemAdmin) throw new UnauthorizedAccessException();
        return actor;
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AdminSpaces", "Task.View")]
    public async Task<List<TaskAdminSpaceRow>> AdminSpacesAsync()
        => (await spaces.GetAllForAdminAsync(await AdminActorAsync())).Select(s => new TaskAdminSpaceRow(s.Id, s.Key, TaskManagerUi.Name(s.Name, s.NameFa), s.OwnerDepartmentName, s.MemberCount, s.OpenItemCount, s.IsActive)).ToList();

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AdminSpaceHead", "Task.View")]
    public async Task<List<TaskAdminSpaceHeadRow>> AdminSpaceHeadAsync(int id)
    {
        var m = await spaces.GetAdminAsync(id, await AdminActorAsync());
        return m == null ? [] : [new TaskAdminSpaceHeadRow(m.Space.Id, m.Space.Key, m.Space.Name, m.Space.NameFa, m.Space.Description, m.Space.OwnerDepartmentId, m.Space.IsActive)];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AdminMembers", "Task.View")]
    public async Task<List<TaskAdminMemberRow>> AdminMembersAsync(int id)
        => (await spaces.GetAdminAsync(id, await AdminActorAsync()))?.Members.Select(m => new TaskAdminMemberRow(m.Id, m.Name, localizer["Tm_Role_" + m.Role].Value, m.Role, m.IsActive)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AdminTypes", "Task.View")]
    public async Task<List<TaskAdminTypeRow>> AdminTypesAsync(int id)
        => (await spaces.GetAdminAsync(id, await AdminActorAsync()))?.Types.Select(t => new TaskAdminTypeRow(t.Id, TaskManagerUi.Name(t.Name, t.NameFa), t.Icon, t.IsSubtask, t.IsActive, !t.IsActive)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AdminStatuses", "Task.View")]
    public async Task<List<TaskAdminStatusRow>> AdminStatusesAsync(int id)
        => (await spaces.GetAdminAsync(id, await AdminActorAsync()))?.Statuses.Select(s => new TaskAdminStatusRow(s.Id, s.Name, s.NameFa, localizer["Tm_Category_" + s.Category].Value, s.Category, s.SortOrder, s.IsActive)).ToList() ?? [];

    // every pair of active statuses (not a status with itself) with "true" when the move is allowed: the cells of the transition matrix; the id of a cell is the space
    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "AdminTransitions", "Task.View")]
    public async Task<List<TaskAdminTransitionRow>> AdminTransitionsAsync(int id)
    {
        var m = await spaces.GetAdminAsync(id, await AdminActorAsync());
        if (m == null) return [];
        var active = m.Statuses.Where(x => x.IsActive).ToList();
        return active.SelectMany(from => active.Where(to => to.Id != from.Id).Select(to => new TaskAdminTransitionRow(id, from.Id.ToString(), TaskManagerUi.Name(from.Name, from.NameFa), to.Id.ToString(), TaskManagerUi.Name(to.Name, to.NameFa),
            m.Transitions.Contains((from.Id, to.Id)) ? "true" : "false"))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "DepartmentOptions", "Task.View")]
    public async Task<List<TaskChoice>> DepartmentOptionsAsync()
    {
        await AdminActorAsync();
        return [new TaskChoice("", localizer["Tm_NoDepartment"].Value), .. (await spaces.GetDepartmentsAsync()).Select(d => new TaskChoice(d.Id.ToString(), d.Name))];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "NewMemberOptions", "Task.View")]
    public async Task<List<TaskChoice>> NewMemberOptionsAsync(int id)
    {
        var actor = await AdminActorAsync();
        var members = (await spaces.GetAdminAsync(id, actor))?.Members.Select(m => m.EmployeeId).ToHashSet() ?? [];
        return (await spaces.GetActiveEmployeesAsync()).Where(e => !members.Contains(e.EmployeeId)).Select(e => new TaskChoice(e.EmployeeId.ToString(), e.Name)).ToList();
    }

    private async Task<WorkItemDetailDto?> DetailAsync(int id) => await tasks.GetDetailAsync(id, await ActorAsync());

    private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskHead", "Task.View")]
    public async Task<List<TaskHeadRow>> TaskHeadAsync(int id)
    {
        var d = await DetailAsync(id);
        if (d == null) return [];
        var i = d.Item;
        var subtaskType = d.Types.FirstOrDefault(t => t.IsSubtask);
        string? related = string.IsNullOrEmpty(d.RelatedType) ? null : d.RelatedType == "Letter" ? localizer["Tm_Related_Letter"].Value + " #" + d.RelatedId : d.RelatedType == "Meeting" ? localizer["Tm_Related_Meeting"].Value + " #" + d.RelatedId : d.RelatedType + " #" + d.RelatedId;
        string? relatedUrl = d.RelatedType == "Letter" ? "/Letter/Details/" + d.RelatedId : d.RelatedType == "Meeting" ? "/p/meeting-details?id=" + d.RelatedId : null;
        return [new TaskHeadRow(i.Id, i.Key ?? "#" + i.Id, i.Title, i.TypeName == null ? localizer["Tm_Personal"].Value : TaskManagerUi.Name(i.TypeName, i.TypeNameFa), TaskManagerUi.Name(d.WorkSpaceName, d.WorkSpaceNameFa), i.WorkSpaceKey ?? "",
            TaskManagerUi.StatusLabel(localizer, i), i.StatusCategory, i.IsOverdue, !i.IsActive, d.Description, TaskManagerUi.Priority(localizer, i.Priority), i.StoryPoints, i.StartDate, i.DueDate, i.CreatedDate, d.CompletedDate,
            d.SprintName ?? localizer["Tm_Backlog"].Value, i.AssigneeName ?? localizer["Tm_Unassigned"].Value, i.ReporterName ?? "-", d.AssignedByName != null && d.AssignedByName != i.ReporterName ? d.AssignedByName : null, related, relatedUrl,
            d.Watchers.Count > 0 ? string.Join(TaskManagerUi.IsFa ? "، " : ", ", d.Watchers) : "-", d.CompletionNote, i.RowVersion, i.TypeId, i.Priority, i.WorkSpaceId, i.SprintId, i.ParentId,
            d.IsLegacy, d.CanEdit, d.CanTransition && d.AllowedTransitions.Count > 0, d.CanAssign, d.CanComment, d.CanArchive, d.CanLink, d.IsWatching, d.IsWatching ? "false" : "true", i.IsActive ? "true" : "false",
            d.CanEdit && subtaskType != null && i.ParentId == null && !d.IsLegacy, subtaskType?.Id, d.IsLegacy ? "tm-transition-legacy" : "tm-transition-item")];
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskSubtasks", "Task.View")]
    public async Task<List<TaskWorkRow>> TaskSubtasksAsync(int id)
        => (await DetailAsync(id))?.Subtasks.Select(i => new TaskWorkRow(i.Id, i.Key ?? "#" + i.Id, i.WorkSpaceKey ?? localizer["Tm_Personal"].Value, i.Title, i.TypeName == null ? null : TaskManagerUi.Name(i.TypeName, i.TypeNameFa), TaskManagerUi.StatusLabel(localizer, i),
            TaskManagerUi.Priority(localizer, i.Priority), i.AssigneeName ?? localizer["Tm_Unassigned"].Value, i.DueDate, i.IsOverdue, i.StoryPoints, !i.IsActive)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskLinks", "Task.View")]
    public async Task<List<TaskLinkRow>> TaskLinksAsync(int id)
        => (await DetailAsync(id))?.Links.Select(l => new TaskLinkRow(l.Id, TaskManagerUi.LinkType(localizer, l.LinkType, l.Outward), l.OtherVisible ? l.OtherKey ?? "#" + l.OtherId : null, l.OtherVisible ? l.OtherTitle : localizer["Tm_RestrictedItem"].Value,
            l.OtherVisible ? localizer["Tm_Category_" + l.OtherStatusCategory].Value : null, l.OtherId, l.OtherVisible, l.CanRemove)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskComments", "Task.View")]
    public async Task<List<TaskCommentRow>> TaskCommentsAsync(int id)
        => (await DetailAsync(id))?.Comments.Select(c => new TaskCommentRow(c.Id, c.AuthorName, c.CreatedDate, c.IsDeleted ? localizer["Tm_CommentDeleted"].Value : c.Body, c.IsDeleted, c.CanDelete)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskHistory", "Task.View")]
    public async Task<List<TaskHistoryRow>> TaskHistoryAsync(int id)
        => (await tasks.GetHistoryAsync(id, await ActorAsync()))?.Select((h, n) => new TaskHistoryRow(n + 1, h.Timestamp, h.UserName, h.Action, h.Changes)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskTypeOptions", "Task.View")]
    public async Task<List<TaskChoice>> TaskTypeOptionsAsync(int id)
    {
        var d = await DetailAsync(id);
        return d == null ? [] : d.Types.Where(t => !t.IsSubtask || d.Item.ParentId != null || t.Id == d.Item.TypeId).Select(t => new TaskChoice(t.Id.ToString(), TaskManagerUi.Name(t.Name, t.NameFa))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskAssigneeOptions", "Task.View")]
    public async Task<List<TaskChoice>> TaskAssigneeOptionsAsync(int id)
    {
        var d = await DetailAsync(id);
        if (d == null) return [];
        var candidates = (await tasks.GetEligibleAssigneesAsync(d.Item.WorkSpaceId, await ActorAsync())).Candidates;
        var rows = new List<TaskChoice> { new("", localizer["Tm_Unassigned"].Value) };
        rows.AddRange(candidates.Select(e => new TaskChoice(e.EmployeeId.ToString(), e.Name)));
        if (d.Item.AssigneeEmployeeId != null && candidates.All(e => e.EmployeeId != d.Item.AssigneeEmployeeId)) rows.Add(new TaskChoice(d.Item.AssigneeEmployeeId.ToString()!, d.Item.AssigneeName + " (" + localizer["Tm_NotEligible"].Value + ")"));
        return rows;
    }

    [PEMS.Application.Common.PemsOperation("TaskManagerPage", "TaskTransitionOptions", "Task.View")]
    public async Task<List<TaskChoice>> TaskTransitionOptionsAsync(int id)
    {
        var d = await DetailAsync(id);
        if (d == null) return [];
        return d.IsLegacy ? d.AllowedTransitions.Select(o => new TaskChoice(o.Value, TaskManagerUi.LegacyStatus(localizer, o.Value))).ToList()
            : d.AllowedTransitions.Select(o => new TaskChoice((o.StatusId ?? 0).ToString(), TaskManagerUi.Name(o.Name, o.NameFa))).ToList();
    }
}
