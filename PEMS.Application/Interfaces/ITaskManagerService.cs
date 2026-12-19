using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// Task Manager روی همان TaskItem. هر عملیات با TaskActor (هویت سرور) و دسترسی سطح-شیء کنترل می‌شود: دانستن شناسه
/// دسترسی نمی‌دهد. مجوزهای نقش موجود (Task.View/Create/Edit) دروازه‌ی اول‌اند و قواعد سطح-شیء (مسئول/محول‌کننده/
/// گزارش‌دهنده/ناظر/عضو فضا/Lead) دروازه‌ی دوم. وضعیت‌های فضا فقط تغییر وضعیت عادی‌اند؛ تأیید رسمی فقط با
/// PEMS.WorkflowPlatform. هیچ مسئولی به‌صورت خودکار/پیش‌فرض انتخاب نمی‌شود.
/// </summary>
public interface ITaskManagerService
{
    /// <summary>TaskActor از کاربر احرازشده‌ی سرور؛ EmployeeId از ApplicationUser.EmployeeId (بدون حدس).</summary>
    Task<TaskActor> ResolveActorAsync(int? userId, IReadOnlyList<string> roles, string? displayName);

    Task<List<WorkSpaceDto>> GetAccessibleSpacesAsync(TaskActor actor);
    Task<WorkSpaceViewDto?> GetSpaceViewAsync(string key, TaskActor actor);
    Task<BacklogDto?> GetBacklogAsync(string key, TaskActor actor);
    Task<BoardDto?> GetBoardAsync(string key, TaskActor actor);
    Task<PagedResult<WorkItemListItemDto>> QueryAsync(WorkItemQuery query, TaskActor actor);
    Task<WorkItemDetailDto?> GetDetailAsync(int id, TaskActor actor);
    Task<List<WorkItemHistoryEntryDto>?> GetHistoryAsync(int id, TaskActor actor);

    /// <summary>مسئولان مجاز: وظیفه‌ی شخصی = کارمندان فعال؛ وظیفه‌ی فضا = اعضای فعال همان فضا.</summary>
    Task<AssigneeResolutionDto> GetEligibleAssigneesAsync(int? workSpaceId, TaskActor actor);
}
