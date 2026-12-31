using Microsoft.EntityFrameworkCore;
using PEMS.Application.Organization;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>The only way from a requester to a manager: valid primary position, parent position (level times), valid holder. The actor resolver and the page
/// that shows the direct manager both use it. It only reads, and has no short cut to the CEO, an administrator, a department, a team supervisor or the first
/// manager found.</summary>
public static class OrganizationManagerChain
{
    public static async Task<ManagerChainResult> WalkAsync(PEMSDbContext ctx, int employeeId, int level, DateTime now, CancellationToken ct = default)
    {
        var result = new ManagerChainResult();
        var positions = (await ctx.Positions.AsNoTracking()
                .Select(p => new { p.PositionId, p.Title, p.PositionCode, p.ParentPositionId, p.IsActive }).ToListAsync(ct))
            .ToDictionary(p => p.PositionId);
        string PName(int id) => positions.TryGetValue(id, out var p)
            ? (string.IsNullOrWhiteSpace(p.PositionCode) ? p.Title : $"{p.Title} [{p.PositionCode}]") : $"#{id}";

        var emp = await ctx.Employees.AsNoTracking().Where(e => e.EmployeeId == employeeId)
            .Select(e => new { e.FirstName, e.LastName }).FirstOrDefaultAsync(ct);
        result.Path.Add(Say("organization.employee", emp == null ? "#" + employeeId : (emp.FirstName + " " + emp.LastName).Trim()));

        var primaries = (await ctx.EmployeeAssignments.AsNoTracking().Where(a => a.EmployeeId == employeeId && a.IsActive && a.IsPrimary).ToListAsync(ct))
            .Where(a => a.IsEffective(now)).ToList();
        if (primaries.Count == 0)
            return Fail(result, OrganizationIssueCodes.EmployeeNoPrimaryPosition,
            Say("organization.employeeNoEffectivePrimaryPosition"));
        if (primaries.Count > 1)
            return Fail(result, OrganizationIssueCodes.MultiplePrimaryPositions,
            Say("organization.employeeMoreThanOneEffective"));

        var current = primaries[0].PositionId;
        result.RequesterPositionId = current;
        if (!positions.TryGetValue(current, out var curPos) || !curPos.IsActive)
            return Fail(result, OrganizationIssueCodes.PrimaryPositionInactive,
                Say("organization.primaryPositionInactive", PName(current)));
        result.Path.Add(Say("organization.primaryPosition", PName(current)));

        var visited = new HashSet<int> { current };
        for (var step = 1; step <= Math.Max(level, 1); step++)
        {
            var parentId = positions[current].ParentPositionId;
            if (!parentId.HasValue)
            {
                if (step == 1) return Fail(result, OrganizationIssueCodes.RootPosition,
                    Say("organization.rootPosition", PName(current)));
                result.NoSuperior = true;
                result.Path.Add(Say("organization.noSuperior"));
                return result;
            }
            if (parentId.Value == current)
                return Fail(result, OrganizationIssueCodes.SelfParent,
                    Say("organization.ownParent", PName(current)));
            if (!visited.Add(parentId.Value))
                return Fail(result, OrganizationIssueCodes.HierarchyCycle,
                Say("organization.hierarchyLoops"));
            if (!positions.TryGetValue(parentId.Value, out var par) || !par.IsActive)
                return Fail(result, OrganizationIssueCodes.ParentPositionInactive,
                    Say("organization.parentPositionInactive", PName(parentId.Value)));
            current = parentId.Value;
            result.Path.Add(step == 1 ? Say("organization.parentPosition", PName(current)) : Say("organization.parentPositionLevel", step, PName(current)));
        }
        result.ResolvedPositionId = current;
        return await AddHoldersAsync(ctx, result, current, PName(current), employeeId, now, ct);
    }

    private static ManagerChainResult Fail(ManagerChainResult result, string code, string detail)
    {
        result.IssueCode = code; result.Detail = detail; result.Path.Add("✗ " + code); return result;
    }

    private static async Task<ManagerChainResult> AddHoldersAsync(PEMSDbContext ctx, ManagerChainResult result, int positionId, string position, int employeeId,
        DateTime now, CancellationToken ct)
    {
        var all = await ctx.EmployeeAssignments.AsNoTracking().Where(a => a.PositionId == positionId && a.IsActive).ToListAsync(ct);
        var holders = all.Where(a => a.IsEffective(now)).Select(a => a.EmployeeId).Distinct().ToList();
        if (holders.Count == 0)
            return Fail(result, all.Count == 0 ? OrganizationIssueCodes.ParentPositionVacant : OrganizationIssueCodes.AssignmentExpired,
                all.Count == 0 ? Say("organization.positionVacant", position)
                    : Say("organization.positionAssignmentNotValidNow", position));

        var info = await ctx.Employees.AsNoTracking().Where(e => holders.Contains(e.EmployeeId)).Select(e => new { e.EmployeeId, e.IsActive }).ToListAsync(ct);
        var active = holders.Where(h => info.Any(i => i.EmployeeId == h && i.IsActive)).ToList();
        if (active.Count == 0)
            return Fail(result, OrganizationIssueCodes.HolderEmployeeInactive,
            Say("organization.holderInactive", position));
        if (active.All(h => h == employeeId))
            return Fail(result, OrganizationIssueCodes.SelfManager,
            Say("organization.managerIsEmployee"));

        result.HolderEmployeeIds.AddRange(active.Where(h => h != employeeId));
        result.Path.Add(Say("organization.holder"));
        return result;
    }
}
