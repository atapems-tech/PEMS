using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// Task Manager (فضاها، Backlog، Board، Sprint، همه‌ی کارها، پیکربندی فضا). Controller نازک: هر تصمیم دسترسی/اعتبارسنجی
/// در ITaskManagerService/IWorkSpaceService (TaskAccess). دروازه‌ی نقش همان مجوزهای موجود Task.View/Create/Edit؛
/// پیکربندی فضا فقط SystemAdmin. شناسه‌ای که کاربر نمی‌بیند = 404.
/// </summary>
public class TaskManagerController : Controller
{
    private readonly ITaskManagerService _tasks;
    private readonly ICurrentUserService _currentUser;
    private readonly IPermissionService _permissions;
    private readonly IStringLocalizer<SharedResource>? _l;

    public TaskManagerController(ITaskManagerService tasks, ICurrentUserService currentUser,
        IPermissionService permissions, IStringLocalizer<SharedResource>? localizer = null)
    {
        _tasks = tasks;
        _currentUser = currentUser;
        _permissions = permissions;
        _l = localizer;
    }

    private Task<TaskActor> ActorAsync() => _tasks.ResolveActorAsync(_currentUser.UserId, _currentUser.Roles, _currentUser.FullName);
    private Task<bool> Can(string action) => _permissions.HasPermissionAsync(_currentUser.Roles, "Task", action);
    private string Text(string key) => _l != null ? _l[key].Value : key;
    private bool WantsJson => string.Equals(Request?.Headers["X-Requested-With"].ToString(), "fetch", StringComparison.Ordinal);

    private IActionResult Back(string? returnUrl, string fallbackAction = "Index", object? routeValues = null) =>
        !string.IsNullOrEmpty(returnUrl) && Url != null && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : fallbackAction == "Index" ? Redirect("/p/task-manager") : RedirectToAction(fallbackAction, routeValues);

    // ==================================================================================== pages

    // SCRUM-831: the start page (the spaces of the user) is the definition /p/task-manager over ITaskManagerPagesOperations.

    // SCRUM-831: AllWork is the definition page /p/task-all-work over ITaskManagerPagesOperations.AllWorkAsync (also "my tasks").
}
