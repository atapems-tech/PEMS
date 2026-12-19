using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Persistence.Services.TaskManager;

namespace PEMS.Web.Functions.Tasks;

/// <summary>
/// پیکربندی فضاها فقط با SystemAdmin (فضا، اعضا، طرح وضعیت، گذارها، انواع). Sprintها با Lead همان فضا.
/// هیچ عضو/واحد/مسئولی ساخته یا حدس زده نمی‌شود: اعضا فقط از کارمندان فعال موجود و واحد فقط از Departmentهای موجود.
/// </summary>
public class WorkSpaceService : IWorkSpaceService
{
    private readonly PEMSDbContext _ctx;
    private readonly IPermissionService _permissions;

    public WorkSpaceService(PEMSDbContext ctx, IPermissionService permissions)
    {
        _ctx = ctx;
        _permissions = permissions;
    }

    // ==================================================================================== sprints (Lead)

    private async Task<bool> IsLeadAsync(int workSpaceId, TaskActor actor)
    {
        var access = await TaskAccess.LoadAsync(_ctx, _permissions, actor);
        return access.CanRank(workSpaceId);
    }

    private static string? ValidateSprint(string name, string? goal, DateTime? start, DateTime? end)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150) return "Tm_Err_NameRequired";
        if (goal?.Length > 1000) return "Tm_Err_TooLong";
        if (start.HasValue && end.HasValue && start.Value.Date > end.Value.Date) return "Tm_Err_StartAfterDue";
        return null;
    }

    public async Task<TmResult> CreateSprintAsync(int workSpaceId, string name, string? goal, DateTime? start, DateTime? end, TaskActor actor)
    {
        if (!await IsLeadAsync(workSpaceId, actor)) return TmResult.Fail("Tm_Err_NotAuthorized");
        var error = ValidateSprint(name, goal, start, end);
        if (error != null) return TmResult.Fail(error);
        var sprint = new Sprint { WorkSpaceId = workSpaceId, Name = name.Trim(), Goal = Clean(goal), StartDate = start, EndDate = end, State = SprintStates.Future, CreatedDate = DateTime.Now };
        _ctx.Sprints.Add(sprint);
        await _ctx.SaveChangesAsync();
        return TmResult.Ok(sprint.SprintId);
    }

    public async Task<TmResult> UpdateSprintAsync(int sprintId, string name, string? goal, DateTime? start, DateTime? end, TaskActor actor)
    {
        var s = await _ctx.Sprints.FirstOrDefaultAsync(x => x.SprintId == sprintId);
        if (s == null) return TmResult.Fail("Tm_Err_NotFound");
        if (!await IsLeadAsync(s.WorkSpaceId, actor)) return TmResult.Fail("Tm_Err_NotAuthorized");
        if (s.State == SprintStates.Closed) return TmResult.Fail("Tm_Err_SprintClosed");
        var error = ValidateSprint(name, goal, start, end);
        if (error != null) return TmResult.Fail(error);
        s.Name = name.Trim();
        s.Goal = Clean(goal);
        s.StartDate = start;
        s.EndDate = end;
        await _ctx.SaveChangesAsync();
        return TmResult.Ok(s.SprintId);
    }

    public async Task<TmResult> StartSprintAsync(int sprintId, TaskActor actor)
    {
        var s = await _ctx.Sprints.FirstOrDefaultAsync(x => x.SprintId == sprintId);
        if (s == null) return TmResult.Fail("Tm_Err_NotFound");
        if (!await IsLeadAsync(s.WorkSpaceId, actor)) return TmResult.Fail("Tm_Err_NotAuthorized");
        if (s.State != SprintStates.Future) return TmResult.Fail("Tm_Err_SprintState");
        if (await _ctx.Sprints.AnyAsync(x => x.WorkSpaceId == s.WorkSpaceId && x.State == SprintStates.Active))
            return TmResult.Fail("Tm_Err_ActiveSprintExists");
        s.State = SprintStates.Active;
        s.StartDate ??= DateTime.Today;
        try
        {
            await _ctx.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // ایندکس یکتای فیلترشده‌ی UX_Sprints_OneActivePerSpace: شروع هم‌زمان دو Sprint
            _ctx.ChangeTracker.Clear();
            return TmResult.Fail("Tm_Err_ActiveSprintExists");
        }
        return TmResult.Ok(s.SprintId);
    }

    public async Task<TmResult> CompleteSprintAsync(int sprintId, int? moveUnfinishedToSprintId, TaskActor actor)
    {
        var s = await _ctx.Sprints.FirstOrDefaultAsync(x => x.SprintId == sprintId);
        if (s == null) return TmResult.Fail("Tm_Err_NotFound");
        if (!await IsLeadAsync(s.WorkSpaceId, actor)) return TmResult.Fail("Tm_Err_NotAuthorized");
        if (s.State != SprintStates.Active) return TmResult.Fail("Tm_Err_SprintState");
        if (moveUnfinishedToSprintId is int targetId &&
            (targetId == sprintId || !await _ctx.Sprints.AnyAsync(x => x.SprintId == targetId && x.WorkSpaceId == s.WorkSpaceId && x.State == SprintStates.Future)))
            return TmResult.Fail("Tm_Err_InvalidSprint");

        var unfinished = await _ctx.TaskItems
            .Where(t => t.SprintId == sprintId && t.IsActive && t.Status != TaskItemStatuses.Completed && t.Status != TaskItemStatuses.Cancelled)
            .OrderBy(t => t.Rank).ToListAsync();
        var baseRank = (await _ctx.TaskItems.Where(t => t.WorkSpaceId == s.WorkSpaceId && t.SprintId == moveUnfinishedToSprintId).MaxAsync(t => (double?)t.Rank) ?? 0);
        foreach (var t in unfinished)
        {
            t.SprintId = moveUnfinishedToSprintId;
            t.Rank = ++baseRank;
            t.ModifiedDate = DateTime.Now;
        }
        // وظایف تمام‌شده در Sprint بسته باقی می‌مانند (سابقه‌ی Sprint)
        s.State = SprintStates.Closed;
        s.CompletedDate = DateTime.Now;
        await _ctx.SaveChangesAsync();
        return TmResult.Ok(s.SprintId);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
