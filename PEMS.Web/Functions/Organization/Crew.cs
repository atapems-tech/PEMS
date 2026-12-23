using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;
using System.Globalization;

namespace PEMS.Web.Functions.Organization;

public sealed record CrewRow(int CrewId, string Code, string Name, string WorkOrder, int MemberCount, string Members);
public sealed record CrewMemberRow(int CrewMemberId, string Crew, string Employee, string Role);

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module organization: the operations of the area Crew, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-677: what CrewController showed and did, over the crew service and the phase access of the work order.
/// Contract: The crews (SCRUM-677) as operations: the crew list with its active members, the member lines (the employee, work order and role choices are the entity-options sources crew-employees, crew-work-orders and crew-roles, SCRUM-1107), and the three commands of CrewController (a new crew, add or reactivate a member, remove a member). A crew tied to a work order goes through the phase access of the work order (phase, permission) and records its change like before; the guard answer is the error text. Permissions: Crew.View, Crew.Create, Crew.Edit.
/// </summary>
public sealed class CrewFunctions(PEMSDbContext context, ICrewService crews, IRecordPhaseAccess phaseAccess)
{
    // a crew of a work order is a part of the phase access of that model
    private const string Model = "work.work-order";
    private const string Part = "Crew";

    [PEMS.Application.Common.PemsOperation("CrewAdmin", "Crews", "Crew.View")]
    public async Task<List<CrewRow>> CrewsAsync()
    {
        var list = await context.Crews.AsNoTracking().Include(x => x.WorkOrder).Include(x => x.Members.Where(m => m.IsActive)).ThenInclude(m => m.Employee).Include(x => x.Members.Where(m => m.IsActive)).ThenInclude(m => m.Role)
            .Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync();
        return list.Select(c => new CrewRow(c.CrewId, c.Code, c.Name, c.WorkOrder?.WorkOrderNumber ?? "", c.Members.Count(m => m.IsActive),
            string.Join(", ", c.Members.Where(m => m.IsActive).Select(m => (m.Employee?.FirstName + " " + m.Employee?.LastName).Trim() + " (" + (m.Role?.Name ?? "") + ")")))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("CrewAdmin", "Members", "Crew.View")]
    public async Task<List<CrewMemberRow>> MembersAsync()
    {
        var list = await context.CrewMembers.AsNoTracking().Include(x => x.Crew).Include(x => x.Employee).Include(x => x.Role).Where(x => x.IsActive && x.Crew != null && x.Crew.IsActive).OrderBy(x => x.Crew!.Name).ToListAsync();
        return list.Select(m => new CrewMemberRow(m.CrewMemberId, m.Crew!.Name, (m.Employee?.FirstName + " " + m.Employee?.LastName).Trim(), m.Role?.Name ?? "")).ToList();
    }

    // the phase access of the work order (phase and permission) for a crew tied to a work order; the denial text is the answer
    private async Task<string?> DeniedAsync(int? workOrderId, string action, string? recordRef, PhaseCaller caller)
    {
        if (workOrderId is null) return null;
        var result = await phaseAccess.AuthorizeAsync(Model, workOrderId.Value, Part, action, caller, null, recordRef);
        return result.Allowed ? null : result.Message.In(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa");
    }

    private async Task RecordAsync(int? workOrderId, string action, string? recordRef, string? before, string? after, PhaseCaller caller)
    {
        if (workOrderId is null) return;
        try { await phaseAccess.RecordChangeAsync(Model, workOrderId.Value, Part, action, caller, recordRef, null, before, after); }
        catch (Exception) { context.ChangeTracker.Clear(); /* the audit is best effort: the change is already saved */ }
    }

    [PEMS.Application.Common.PemsOperation("CrewAdmin", "CreateCrew", "Crew.Create")]
    public async Task<(bool Success, string? Error)> CreateCrewAsync(int? userId, string? userName, int? employeeId, List<string> userRoles, string? ip, string code, string name, int? workOrderId = null)
    {
        var caller = new PhaseCaller(userId, userName, employeeId, userRoles, ip);
        var denied = await DeniedAsync(workOrderId, "Add", code, caller);
        if (denied is not null) return (false, denied);
        var (success, error, crewId) = await crews.CreateAsync(code, name, workOrderId);
        if (success) await RecordAsync(workOrderId, "Add", crewId?.ToString(), null, $"Code={code}; Name={name}", caller);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("CrewAdmin", "AddMember", "Crew.Edit")]
    public async Task<(bool Success, string? Error)> AddMemberAsync(int? userId, string? userName, int? employeeId, List<string> userRoles, string? ip, int crewId, int employeeIdToAdd, int roleId)
    {
        var caller = new PhaseCaller(userId, userName, employeeId, userRoles, ip);
        var workOrderId = await context.Crews.Where(x => x.CrewId == crewId).Select(x => x.WorkOrderId).FirstOrDefaultAsync();
        var denied = await DeniedAsync(workOrderId, "Add", crewId.ToString(), caller);
        if (denied is not null) return (false, denied);
        try
        {
            await crews.AddOrReactivateMemberAsync(crewId, employeeIdToAdd, roleId);
            await RecordAsync(workOrderId, "Add", crewId.ToString(), null, $"EmployeeId={employeeIdToAdd}; RoleId={roleId}", caller);
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    [PEMS.Application.Common.PemsOperation("CrewAdmin", "RemoveMember", "Crew.Edit")]
    public async Task<(bool Success, string? Error)> RemoveMemberAsync(int? userId, string? userName, int? employeeId, List<string> userRoles, string? ip, int crewMemberId)
    {
        var caller = new PhaseCaller(userId, userName, employeeId, userRoles, ip);
        var workOrderId = await context.CrewMembers.Where(x => x.CrewMemberId == crewMemberId).Select(x => x.Crew!.WorkOrderId).FirstOrDefaultAsync();
        var denied = await DeniedAsync(workOrderId, "Remove", crewMemberId.ToString(), caller);
        if (denied is not null) return (false, denied);
        try
        {
            await crews.RemoveMemberAsync(crewMemberId);
            await RecordAsync(workOrderId, "Remove", crewMemberId.ToString(), $"CrewMemberId={crewMemberId}; Active=true", "Active=false", caller);
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
