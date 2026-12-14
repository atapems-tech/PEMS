using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using System.Globalization;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Organization;

public sealed record TeamRow(int TeamId, string Code, string Name, string Group, string Discipline, string Shift, string Supervisor, int Members);

/// <summary>The header of the team page (one row).</summary>
public sealed record TeamProfileRow(string Name, string Code, string Kind, string Discipline, string Supervisor, int Members, int Positions, int VacantPositions);

public sealed record TeamMemberRow(int TeamMemberId, int EmployeeId, string Employee, string Role, string Joined);

public sealed record TeamNodeRow(int TeamId, string Code, string Name, string Kind, string Supervisor, int Members, int Positions, int VacantPositions);

public sealed record TeamPositionRow(int PositionId, string Title, string Description, int SortOrder, string Occupant, string Status, string Since);

public sealed record TeamAssignmentRow(string Position, string Employee, string Started, string Ended, string Notes);

public sealed record TeamChoiceRow(string Value, string Label);

/// <summary>The answer of a team write: <c>Error</c> is the refusal, or the message to show when <c>Success</c>.</summary>
public sealed record TeamResult(bool Success, string? Error);

/// <summary>
/// The Team pages as operations (SCRUM-682's neighbour, SCRUM-757): the team list, the team page (members, sub-teams, positions, assignment history) and the writes of the controller, over the same
/// ITeamService and IOrganizationStructureService. The discipline scope is the old rule: SystemAdmin and EngineeringManager work across disciplines, everybody else only in the discipline of their own
/// employee record (fail closed). The organization chart shell stays in the controller; its JSON reads are operations served at /x/team-* (SCRUM-831).
/// </summary>
public sealed record TeamMemberChoice(int EmployeeId, string Name, string Role);
public sealed record TeamChartChoice(string Value, string Label);

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): in the named-function home of the module organization: the team list, team page, organization chart reads and the team writes (same operations, permissions, discipline scope and texts).
/// Was: SCRUM-757: what TeamController read and did, as operations. The discipline scope is the old rule (SystemAdmin and EngineeringManager are cross-discipline; everybody else only in the discipline of their own employee, fail closed).
/// Contract: 
/// </summary>
public sealed class TeamFunctions(PEMSDbContext context, ITeamService teams, IOrganizationStructureService organization)
{
    /// <summary>SCRUM-1319: a message in the language of the request (fa as before, en for an English user).</summary>
    private static string Say(string fa, string en) => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;


    private static readonly TeamResult Refused = new(false, "You may not do this.");

    private static bool Cross(List<string> roles) => roles.Contains(SystemRoles.SystemAdmin) || roles.Contains(SystemRoles.EngineeringManager);

    private async Task<int?> MyDisciplineAsync(string userName)
    {
        if (string.IsNullOrEmpty(userName)) return null;
        var employeeId = await context.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        return employeeId.HasValue ? await context.Employees.AsNoTracking().Where(e => e.EmployeeId == employeeId.Value).Select(e => (int?)e.DisciplineId).FirstOrDefaultAsync() : null;
    }

    private async Task<bool> TeamInScopeAsync(int teamId, int? mine)
        => mine.HasValue && await context.Teams.AsNoTracking().Where(x => x.TeamId == teamId).Select(x => (int?)x.MaintenanceGroup!.DisciplineId).FirstOrDefaultAsync() is { } d && d == mine.Value;

    private async Task<bool> EmployeeInScopeAsync(int employeeId, int? mine)
        => mine.HasValue && await context.Employees.AsNoTracking().Where(x => x.EmployeeId == employeeId).Select(x => (int?)x.DisciplineId).FirstOrDefaultAsync() is { } d && d == mine.Value;

    private async Task<bool> GroupInScopeAsync(int groupId, int? mine)
        => mine.HasValue && await context.MaintenanceGroups.AsNoTracking().Where(x => x.MaintenanceGroupId == groupId).Select(x => (int?)x.DisciplineId).FirstOrDefaultAsync() is { } d && d == mine.Value;

    private async Task<bool> PositionInScopeAsync(int positionId, int? mine)
    {
        if (!mine.HasValue) return false;
        var teamId = await context.Positions.AsNoTracking().Where(x => x.PositionId == positionId).Select(x => x.TeamId).FirstOrDefaultAsync();
        return teamId.HasValue && await TeamInScopeAsync(teamId.Value, mine);
    }

    private async Task<bool> CanSeeTeamAsync(List<string> roles, string userName, int teamId) => Cross(roles) || await TeamInScopeAsync(teamId, await MyDisciplineAsync(userName));

    private static async Task<TeamResult> RunAsync(Func<Task> work, string ok)
    {
        try { await work(); return new(true, ok); }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    [PemsOperation("Team", "List", "Team.View")]
    public async Task<List<TeamRow>> ListAsync()
        => (await context.Teams.AsNoTracking().Include(x => x.MaintenanceGroup).ThenInclude(g => g!.Discipline).Include(x => x.SupervisorEmployee)
                .Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new
                {
                    x.TeamId, x.Code, x.Name, Group = x.MaintenanceGroup != null ? x.MaintenanceGroup.Name : "", Discipline = x.MaintenanceGroup != null && x.MaintenanceGroup.Discipline != null ? x.MaintenanceGroup.Discipline.Name : "",
                    x.Shift, Supervisor = x.SupervisorEmployee != null ? x.SupervisorEmployee.FirstName + " " + x.SupervisorEmployee.LastName : "", Members = x.Members.Count(m => m.IsActive)
                }).ToListAsync())
            .Select(x => new TeamRow(x.TeamId, x.Code, x.Name, x.Group, x.Discipline, x.Shift ?? "", x.Supervisor, x.Members)).ToList();

    [PemsOperation("Team", "Profile", "Team.View")]
    public async Task<List<TeamProfileRow>> ProfileAsync(List<string> userRoles, string userName, int teamId)
    {
        if (!await CanSeeTeamAsync(userRoles, userName, teamId)) return [];
        var t = await organization.GetTeamDetailsAsync(teamId);
        return t is null ? [] : [new TeamProfileRow(t.Name, t.Code, t.NodeKind, t.DisciplineName ?? "", t.SupervisorName ?? "", t.MemberCount, t.PositionCount, t.VacantPositionCount)];
    }

    [PemsOperation("Team", "Members", "Team.View")]
    public async Task<List<TeamMemberRow>> MembersAsync(List<string> userRoles, string userName, int teamId)
    {
        if (!await CanSeeTeamAsync(userRoles, userName, teamId)) return [];
        return (await context.TeamMembers.AsNoTracking().Include(x => x.Employee).Include(x => x.Role).Where(x => x.TeamId == teamId && x.IsActive).OrderBy(x => x.Employee!.FirstName).ToListAsync())
            .Select(x => new TeamMemberRow(x.TeamMemberId, x.EmployeeId, x.Employee!.FirstName + " " + x.Employee.LastName, x.Role?.Name ?? "", x.JoinedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).ToList();
    }

    [PemsOperation("Team", "SubNodes", "Team.View")]
    public async Task<List<TeamNodeRow>> SubNodesAsync(List<string> userRoles, string userName, int teamId)
    {
        if (!await CanSeeTeamAsync(userRoles, userName, teamId)) return [];
        var t = await organization.GetTeamDetailsAsync(teamId);
        return t?.Children.Select(c => new TeamNodeRow(c.TeamId, c.Code, c.Name, c.NodeKind, c.SupervisorName ?? "", c.MemberCount, c.PositionCount, c.VacantPositionCount)).ToList() ?? [];
    }

    [PemsOperation("Team", "Positions", "Team.View")]
    public async Task<List<TeamPositionRow>> PositionsAsync(List<string> userRoles, string userName, int teamId)
    {
        if (!await CanSeeTeamAsync(userRoles, userName, teamId)) return [];
        var t = await organization.GetTeamDetailsAsync(teamId);
        return t?.Positions.Where(p => p.IsActive).OrderBy(p => p.SortOrder).ThenBy(p => p.Title)
            .Select(p => new TeamPositionRow(p.PositionId, p.Title, p.Description ?? "", p.SortOrder, p.CurrentAssignment?.EmployeeName ?? "", p.IsVacant ? "Vacant" : "Occupied",
                p.CurrentAssignment is null ? "" : p.CurrentAssignment.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).ToList() ?? [];
    }

    [PemsOperation("Team", "AssignmentHistory", "Team.View")]
    public async Task<List<TeamAssignmentRow>> AssignmentHistoryAsync(List<string> userRoles, string userName, int teamId)
    {
        if (!await CanSeeTeamAsync(userRoles, userName, teamId)) return [];
        var t = await organization.GetTeamDetailsAsync(teamId);
        return t?.Positions.SelectMany(p => p.History.Select(h => new { p.Title, h })).OrderByDescending(x => x.h.StartDate)
            .Select(x => new TeamAssignmentRow(x.Title, x.h.EmployeeName, x.h.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), x.h.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", x.h.Notes ?? "")).ToList() ?? [];
    }

    private static string Id(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<OrganizationTeamNodeDto> Flatten(IEnumerable<OrganizationGroupNodeDto> groups)
    {
        foreach (var g in groups)
        {
            foreach (var t in FlattenNodes(g.Teams)) yield return t;
            foreach (var t in Flatten(g.Children)) yield return t;
        }
    }

    private static IEnumerable<OrganizationTeamNodeDto> FlattenNodes(IEnumerable<OrganizationTeamNodeDto> nodes)
    {
        foreach (var t in nodes)
        {
            yield return t;
            foreach (var c in FlattenNodes(t.Children)) yield return c;
        }
    }

    [PemsOperation("Team", "VacantPositions", "Team.View")]
    public async Task<List<TeamChoiceRow>> VacantPositionsAsync()
        => Flatten(await organization.GetOrganizationTreeAsync()).Where(t => t.IsActive).SelectMany(t => t.Positions.Where(p => p.IsActive && p.IsVacant).Select(p => new TeamChoiceRow(Id(p.PositionId), $"{t.Name} — {p.Title}"))).OrderBy(x => x.Label).ToList();

    [PemsOperation("Team", "CreateTeam", "Team.Create")]
    public async Task<TeamResult> CreateTeamAsync(List<string> userRoles, string userName, string code, string name, int maintenanceGroupId, string? shift = null, int? supervisorEmployeeId = null)
    {
        if (!Cross(userRoles) && !await GroupInScopeAsync(maintenanceGroupId, await MyDisciplineAsync(userName))) return Refused;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(code)) return new(false, Say("کد و نام تیم الزامی هستند.", "Team code and name are required."));
        if (await context.Teams.AnyAsync(x => x.Name == name.Trim() || x.Code == code.Trim())) return new(false, Say("تیمی با همین کد یا نام از قبل وجود دارد.", "A team with the same code or name already exists."));
        await context.Teams.AddAsync(new Team { Code = code.Trim(), Name = name.Trim(), MaintenanceGroupId = maintenanceGroupId, Shift = shift, SupervisorEmployeeId = supervisorEmployeeId, IsActive = true, CreatedDate = DateTime.Now });
        await context.SaveChangesAsync();
        return new(true, Say("تیم ساخته شد.", "The team was created."));
    }

    [PemsOperation("Team", "AddMember", "Team.Edit")]
    public async Task<TeamResult> AddMemberAsync(List<string> userRoles, string userName, int teamId, int employeeId, int roleId)
    {
        if (!Cross(userRoles)) { var mine = await MyDisciplineAsync(userName); if (!await TeamInScopeAsync(teamId, mine) || !await EmployeeInScopeAsync(employeeId, mine)) return Refused; }
        return await RunAsync(() => teams.AddOrReactivateMemberAsync(teamId, employeeId, roleId), Say("عضو اضافه شد.", "The member was added."));
    }

    [PemsOperation("Team", "RemoveMember", "Team.Edit")]
    public async Task<TeamResult> RemoveMemberAsync(List<string> userRoles, string userName, int teamMemberId)
    {
        if (!Cross(userRoles))
        {
            var teamId = await context.TeamMembers.AsNoTracking().Where(x => x.TeamMemberId == teamMemberId).Select(x => (int?)x.TeamId).FirstOrDefaultAsync();
            if (!teamId.HasValue || !await TeamInScopeAsync(teamId.Value, await MyDisciplineAsync(userName))) return Refused;
        }
        return await RunAsync(() => teams.RemoveMemberAsync(teamMemberId), Say("عضو از تیم خارج شد.", "The member left the team."));
    }

    [PemsOperation("Team", "MoveMember", "Team.Edit")]
    public async Task<TeamResult> MoveMemberAsync(List<string> userRoles, string userName, int employeeId, int fromTeamId, int toTeamId, int roleId)
    {
        if (!Cross(userRoles))
        {
            var mine = await MyDisciplineAsync(userName);
            if (!await TeamInScopeAsync(fromTeamId, mine) || !await TeamInScopeAsync(toTeamId, mine) || !await EmployeeInScopeAsync(employeeId, mine)) return Refused;
        }
        return await RunAsync(() => teams.MoveMemberAsync(employeeId, fromTeamId, toTeamId, roleId), Say("کارمند به تیم جدید منتقل شد.", "The employee moved to the new team."));
    }

    [PemsOperation("Team", "CreateSubTeam", "Team.Create")]
    public async Task<TeamResult> CreateSubTeamAsync(List<string> userRoles, string userName, int maintenanceGroupId, string code, string name, int? parentTeamId = null, string? nodeKind = null, int? supervisorEmployeeId = null)
    {
        if (!Cross(userRoles) && !await GroupInScopeAsync(maintenanceGroupId, await MyDisciplineAsync(userName))) return Refused;
        return await RunAsync(() => organization.CreateTeamNodeAsync(code, name, maintenanceGroupId, parentTeamId, nodeKind ?? "Team", supervisorEmployeeId), Say("زیرمجموعه/شیفت ساخته شد.", "The sub-unit or shift was created."));
    }

    [PemsOperation("Team", "MoveTeamNode", "Team.Edit")]
    public async Task<TeamResult> MoveTeamNodeAsync(List<string> userRoles, string userName, int teamId, int? newParentTeamId = null, int? newMaintenanceGroupId = null)
    {
        if (!Cross(userRoles))
        {
            var mine = await MyDisciplineAsync(userName);
            if (!await TeamInScopeAsync(teamId, mine)) return Refused;
            if (newParentTeamId.HasValue && !await TeamInScopeAsync(newParentTeamId.Value, mine)) return Refused;
            if (newMaintenanceGroupId.HasValue && !await GroupInScopeAsync(newMaintenanceGroupId.Value, mine)) return Refused;
        }
        return await RunAsync(() => organization.MoveTeamNodeAsync(teamId, newParentTeamId, newMaintenanceGroupId), Say("تیم/زیرمجموعه جابه‌جا شد.", "The team or sub-unit was moved."));
    }

    [PemsOperation("Team", "DeactivateTeamNode", "Team.Edit")]
    public async Task<TeamResult> DeactivateTeamNodeAsync(List<string> userRoles, string userName, int teamId)
    {
        if (!Cross(userRoles) && !await TeamInScopeAsync(teamId, await MyDisciplineAsync(userName))) return Refused;
        return await RunAsync(() => organization.DeactivateTeamNodeAsync(teamId), Say("تیم/زیرمجموعه غیرفعال شد.", "The team or sub-unit was deactivated."));
    }

    [PemsOperation("Team", "CreatePosition", "Team.Edit")]
    public async Task<TeamResult> CreatePositionAsync(List<string> userRoles, string userName, string title, int sortOrder, int? teamId = null, string? description = null)
    {
        if (!Cross(userRoles) && (!teamId.HasValue || !await TeamInScopeAsync(teamId.Value, await MyDisciplineAsync(userName)))) return Refused;
        return await RunAsync(() => organization.CreatePositionAsync(teamId, null, title, description, sortOrder), Say("سمت سازمانی ساخته شد.", "The position was created."));
    }

    [PemsOperation("Team", "UpdatePosition", "Team.Edit")]
    public async Task<TeamResult> UpdatePositionAsync(List<string> userRoles, string userName, int positionId, string title, int sortOrder, string? description = null)
    {
        if (!Cross(userRoles) && !await PositionInScopeAsync(positionId, await MyDisciplineAsync(userName))) return Refused;
        return await RunAsync(() => organization.UpdatePositionAsync(positionId, title, description, sortOrder), Say("سمت به‌روزرسانی شد.", "The position was updated."));
    }

    [PemsOperation("Team", "MovePosition", "Team.Edit")]
    public async Task<TeamResult> MovePositionAsync(List<string> userRoles, string userName, int positionId, int? newTeamId = null)
    {
        if (!Cross(userRoles))
        {
            var mine = await MyDisciplineAsync(userName);
            if (!await PositionInScopeAsync(positionId, mine) || (newTeamId.HasValue && !await TeamInScopeAsync(newTeamId.Value, mine))) return Refused;
        }
        return await RunAsync(() => organization.MovePositionAsync(positionId, newTeamId), Say("سمت جابه‌جا شد.", "The position was moved."));
    }

    [PemsOperation("Team", "DeactivatePosition", "Team.Edit")]
    public async Task<TeamResult> DeactivatePositionAsync(List<string> userRoles, string userName, int positionId, string? notes = null)
    {
        if (!Cross(userRoles) && !await PositionInScopeAsync(positionId, await MyDisciplineAsync(userName))) return Refused;
        return await RunAsync(() => organization.DeactivatePositionAsync(positionId, notes), Say("سمت غیرفعال شد.", "The position was deactivated."));
    }

    [PemsOperation("Team", "AssignEmployee", "Team.Edit")]
    public async Task<TeamResult> AssignEmployeeAsync(List<string> userRoles, string userName, int positionId, int employeeId, string? notes = null)
    {
        if (!Cross(userRoles)) { var mine = await MyDisciplineAsync(userName); if (!await PositionInScopeAsync(positionId, mine) || !await EmployeeInScopeAsync(employeeId, mine)) return Refused; }
        return await RunAsync(() => organization.AssignEmployeeAsync(positionId, employeeId, notes), Say("کارمند به سمت تخصیص یافت.", "The employee was assigned to the position."));
    }

    [PemsOperation("Team", "RemoveAssignment", "Team.Edit")]
    public async Task<TeamResult> RemoveAssignmentAsync(List<string> userRoles, string userName, int positionId, string? notes = null)
    {
        if (!Cross(userRoles) && !await PositionInScopeAsync(positionId, await MyDisciplineAsync(userName))) return Refused;
        return await RunAsync(() => organization.RemoveAssignmentAsync(positionId, notes), Say("سمت خالی (Vacant) شد.", "The position is now vacant."));
    }

    [PemsOperation("Team", "MoveEmployee", "Team.Edit")]
    public async Task<TeamResult> MoveEmployeeAsync(List<string> userRoles, string userName, int fromPositionId, int toPositionId, string? notes = null)
    {
        if (!Cross(userRoles))
        {
            var mine = await MyDisciplineAsync(userName);
            var employeeId = await context.EmployeeAssignments.AsNoTracking().Where(x => x.PositionId == fromPositionId && x.IsActive).Select(x => (int?)x.EmployeeId).FirstOrDefaultAsync();
            if (!await PositionInScopeAsync(fromPositionId, mine) || !await PositionInScopeAsync(toPositionId, mine) || !employeeId.HasValue || !await EmployeeInScopeAsync(employeeId.Value, mine)) return Refused;
        }
        return await RunAsync(() => organization.MoveEmployeeAsync(fromPositionId, toPositionId, notes), Say("کارمند به سمت جدید منتقل شد.", "The employee moved to the new position."));
    }

    /// <summary>The organization tree of the chart (served at /x/team-organization-tree), optionally of one discipline.</summary>
    [PemsOperation("Team", "OrganizationTree", "Team.View")]
    public Task<List<PEMS.Application.DTOs.OrganizationGroupNodeDto>> OrganizationTreeAsync(int? disciplineId = null) => organization.GetOrganizationTreeAsync(disciplineId);

    [PemsOperation("Team", "TeamNodeDetails", "Team.View")]
    public Task<PEMS.Application.DTOs.OrganizationTeamNodeDto?> TeamNodeDetailsAsync(int teamId) => organization.GetTeamDetailsAsync(teamId);

    /// <summary>The active members of a team with their role, for the work order forms (served at /x/team-members-of).</summary>
    [PemsOperation("Team", "MembersOf", "Team.View")]
    public async Task<List<TeamMemberChoice>> MembersOfAsync(int teamId)
        => await context.TeamMembers.AsNoTracking().Where(x => x.TeamId == teamId && x.IsActive)
            .Select(x => new TeamMemberChoice(x.EmployeeId, x.Employee!.FirstName + " " + x.Employee.LastName, x.Role!.Name)).ToListAsync();

    /// <summary>SCRUM-841: the active disciplines for the filter of the organization chart (served at /x/team-chart-disciplines).</summary>
    [PemsOperation("Team", "ChartDisciplines", "Team.View")]
    public async Task<List<TeamChartChoice>> ChartDisciplinesAsync()
        => (await context.Disciplines.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.DisciplineId, x.Name }).ToListAsync())
            .Select(x => new TeamChartChoice(x.DisciplineId.ToString(System.Globalization.CultureInfo.InvariantCulture), x.Name)).ToList();
}
