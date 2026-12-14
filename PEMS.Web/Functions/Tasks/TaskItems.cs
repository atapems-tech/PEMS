using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Web.Definitions;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Tasks;

// SCRUM-1320 (W1-D, areas TaskItem and TaskPages): the new personal task and the status step (SCRUM-755), the two task lists and the assignee choices (SCRUM-831) as named actions and
// queries of the module tasks. The code moved unchanged from TaskItemOperations and TaskPagesOperations over the same services: the actor is the current user, the error keys of the task
// manager are translated, and a task the user may not touch is refused as before. Permissions as before: Task.Create, Task.Edit, Task.View (lists), Task.Create (assignee choices).

/// <summary>One row of the two task lists; the status step is offered only when <c>CanMove</c>.</summary>
public sealed record TaskListRow(int Id, string? Key, string Title, string? Description, string? AssignedTo, DateTime? Due, string Priority, string PriorityCode, string Status, string StatusCode, bool Overdue, string? Related, bool CanMove, string? CompletionNote);

/// <summary>The create and status commands over the task manager (same service, same messages).</summary>
public sealed class TaskItemCommands(ITaskManagerService manager, ICurrentUserService currentUser, IStringLocalizer<SharedResource> localizer)
{
    public static TaskItemCommands Of(IServiceProvider services)
        => new(services.GetRequiredService<ITaskManagerService>(), services.GetRequiredService<ICurrentUserService>(), services.GetRequiredService<IStringLocalizer<SharedResource>>());

    private Task<TaskActor> ActorAsync() => manager.ResolveActorAsync(currentUser.UserId, currentUser.Roles, currentUser.FullName);

    private NamedFunctionResult Error(string key) { var text = localizer[key].Value; return NamedFunctionResult.Refused(text, text); }

    public async Task<NamedFunctionResult> CreateAsync(string? title, string? description = null, int? assignedToEmployeeId = null, DateTime? dueDate = null, string? priority = null)
    {
        var result = await manager.CreateAsync(new WorkItemCreateInput
        {
            Title = title ?? "",
            Description = description,
            AssigneeEmployeeId = assignedToEmployeeId,
            DueDate = dueDate,
            Priority = string.IsNullOrWhiteSpace(priority) ? null : priority
        }, await ActorAsync());
        return result.Success ? NamedFunctionResult.Done : Error(result.ErrorKey!);
    }

    /// <summary>The status step; a task the user may not touch is refused (the task manager decides per object), a missing one a message.</summary>
    public async Task<NamedFunctionResult> UpdateStatusAsync(int taskItemId, string? status, string? completionNote = null, string? rowVersion = null)
    {
        var result = await manager.TransitionAsync(taskItemId, null, status ?? "", completionNote, rowVersion, await ActorAsync());
        if (result.Success) return NamedFunctionResult.Done;
        if (result.ErrorKey == "Tm_Err_NotAuthorized") throw new UnauthorizedAccessException();
        return Error(result.ErrorKey!);
    }
}

public static class TaskPageReads
{
    private const int Take = 500;

    public static async Task<List<TaskListRow>> ActionItemsAsync(IServiceProvider services)
        => services.GetRequiredService<ICurrentUserService>().UserId is not { } id ? [] : Rows(services, (await services.GetRequiredService<ITaskService>().GetMyActionItemsAsync(id, page: 1, pageSize: Take)).Items, await CanEditAsync(services));

    public static async Task<List<TaskListRow>> FollowUpAsync(IServiceProvider services)
        => services.GetRequiredService<ICurrentUserService>().UserId is not { } id ? [] : Rows(services, (await services.GetRequiredService<ITaskService>().GetAssignedByMeAsync(id, page: 1, pageSize: Take)).Items, await CanEditAsync(services));

    public static async Task<List<TaskChoice>> AssigneeOptionsAsync(IServiceProvider services)
    {
        var manager = services.GetRequiredService<ITaskManagerService>();
        var user = services.GetRequiredService<ICurrentUserService>();
        return (await manager.GetEligibleAssigneesAsync(null, await manager.ResolveActorAsync(user.UserId, user.Roles, user.FullName))).Candidates.Select(e => new TaskChoice(e.EmployeeId.ToString(), e.Name)).ToList();
    }

    private static Task<bool> CanEditAsync(IServiceProvider services) => services.GetRequiredService<IPermissionService>().HasPermissionAsync(services.GetRequiredService<ICurrentUserService>().Roles, "Task", "Edit");

    private static List<TaskListRow> Rows(IServiceProvider services, IEnumerable<TaskItemDto> items, bool canEdit)
    {
        var localizer = services.GetRequiredService<IStringLocalizer<SharedResource>>();
        return items.Select(t => new TaskListRow(t.TaskItemId, t.ItemKey, t.Title, t.Description, t.AssignedToEmployeeName, t.DueDate, TaskManagerUi.Priority(localizer, t.Priority), t.Priority,
            t.WorkSpaceId != null ? TaskManagerUi.Name(t.StatusName, t.StatusNameFa) : TaskManagerUi.LegacyStatus(localizer, t.Status), t.Status, t.IsOverdue,
            string.IsNullOrEmpty(t.RelatedType) ? null : t.RelatedType + " #" + t.RelatedId,
            canEdit && t.WorkSpaceId == null && TaskItemStatuses.Transitions.TryGetValue(t.Status, out var targets) && targets.Length > 0, t.CompletionNote)).ToList();
    }

    internal static (IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total) Answer(object list) { var rows = NamedRows.Rows(list); return (rows, rows.Count); }
}

/// <summary>A new personal task (old TaskItem.Create).</summary>
public sealed class CreateTaskAction : NamedCommand
{
    public override string Name => "tasks.create-task";
    protected override string? Right => "Task.Create";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => TaskItemCommands.Of(call.Services).CreateAsync(Texts(call).GetValueOrDefault("title"), Texts(call).GetValueOrDefault("description"), NamedArgs.Value<int?>(Texts(call), "assignedToEmployeeId"),
            NamedArgs.Value<DateTime?>(Texts(call), "dueDate"), Texts(call).GetValueOrDefault("priority"));
}

/// <summary>The status step of a task (old TaskItem.UpdateStatus).</summary>
public sealed class UpdateTaskStatusAction : NamedCommand
{
    public override string Name => "tasks.update-task-status";
    protected override string? Right => "Task.Edit";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => TaskItemCommands.Of(call.Services).UpdateStatusAsync(NamedArgs.Value<int>(Texts(call), "taskItemId"), Texts(call).GetValueOrDefault("status"), Texts(call).GetValueOrDefault("completionNote"), Texts(call).GetValueOrDefault("rowVersion"));
}

/// <summary>The tasks assigned to me (old TaskPage.ActionItems).</summary>
public sealed class TaskActionItemsQuery : INamedQuery, ICodePermission
{
    public string Name => "tasks.action-items";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => "Task.View";
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct) => TaskPageReads.Answer(await TaskPageReads.ActionItemsAsync(call.Services));
}

/// <summary>The tasks I assigned (old TaskPage.FollowUp).</summary>
public sealed class TaskFollowUpQuery : INamedQuery, ICodePermission
{
    public string Name => "tasks.follow-up";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => "Task.View";
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct) => TaskPageReads.Answer(await TaskPageReads.FollowUpAsync(call.Services));
}

/// <summary>The assignee choices of the new-task form (old TaskPage.AssigneeOptions).</summary>
public sealed class TaskAssigneeOptionsQuery : INamedQuery, ICodePermission
{
    public string Name => "tasks.assignee-options";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => "Task.Create";
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct) => TaskPageReads.Answer(await TaskPageReads.AssigneeOptionsAsync(call.Services));
}
