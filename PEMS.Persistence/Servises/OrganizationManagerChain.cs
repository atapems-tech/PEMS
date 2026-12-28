using Microsoft.EntityFrameworkCore;
using PEMS.Application.Organization;
using PEMS.Persistence.Context;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>
/// تنها پیاده‌سازی «درخواست‌دهنده ← سمت اصلیِ معتبر ← ParentPosition (level بار) ← دارنده‌ی معتبر». هم Enterprise Actor Resolver
/// و هم صفحه‌ی نمایش مدیر مستقیم از همین استفاده می‌کنند؛ هیچ منطق مشابهی جای دیگر نیست. فقط می‌خواند.
/// بدون میان‌بر مدیرعامل/Admin/Department/Team Supervisor/اولین مدیر موجود.
/// </summary>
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
        const string employeeFa = "کارمند: ";
        result.Path.Add(T(employeeFa, "Employee: ") + (emp == null ? "#" + employeeId : (emp.FirstName + " " + emp.LastName).Trim()));

        var primaries = (await ctx.EmployeeAssignments.AsNoTracking().Where(a => a.EmployeeId == employeeId && a.IsActive && a.IsPrimary).ToListAsync(ct))
            .Where(a => a.IsEffective(now)).ToList();
        if (primaries.Count == 0)
            return Fail(result, OrganizationIssueCodes.EmployeeNoPrimaryPosition,
            T("کارمند سمت اصلی معتبری ندارد.", "The employee has no effective primary position."));
        if (primaries.Count > 1)
            return Fail(result, OrganizationIssueCodes.MultiplePrimaryPositions,
            T("کارمند بیش از یک سمت اصلی معتبر دارد.", "The employee has more than one effective primary position."));

        var current = primaries[0].PositionId;
        result.RequesterPositionId = current;
        if (!positions.TryGetValue(current, out var curPos) || !curPos.IsActive)
            return Fail(result, OrganizationIssueCodes.PrimaryPositionInactive,
                T($"سمت اصلی «{PName(current)}» غیرفعال است.", $"The primary position '{PName(current)}' is inactive."));
        result.Path.Add(T("سمت اصلی: ", "Primary Position: ") + PName(current));

        var visited = new HashSet<int> { current };
        for (var step = 1; step <= Math.Max(level, 1); step++)
        {
            var parentId = positions[current].ParentPositionId;
            if (!parentId.HasValue)
            {
                if (step == 1) return Fail(result, OrganizationIssueCodes.RootPosition,
                    T($"«{PName(current)}» بالاترین سمت است ", $"'{PName(current)}' is a root position without a parent; ")
                        + T("و مدیر مستقیم ندارد.", "there is no Direct Manager."));
                result.NoSuperior = true;
                result.Path.Add(T("مقام بالاتر: ندارد (سمت مدیر مستقیم بالاترین سمت است)", "Superior: none (the direct manager position is the root)"));
                return result;
            }
            if (parentId.Value == current)
                return Fail(result, OrganizationIssueCodes.SelfParent,
                    T($"«{PName(current)}» بالاسر خودش ثبت شده است.", $"'{PName(current)}' is its own parent."));
            if (!visited.Add(parentId.Value))
                return Fail(result, OrganizationIssueCodes.HierarchyCycle,
                T("زنجیره‌ی مدیریت به خودش برمی‌گردد.", "The managerial hierarchy loops back on itself."));
            if (!positions.TryGetValue(parentId.Value, out var par) || !par.IsActive)
                return Fail(result, OrganizationIssueCodes.ParentPositionInactive,
                    T($"سمت بالاتر «{PName(parentId.Value)}» غیرفعال است.", $"Parent position '{PName(parentId.Value)}' is inactive."));
            current = parentId.Value;
            result.Path.Add((step == 1 ? T("سمت بالاتر: ", "Parent Position: ") : T($"سمت بالاتر (سطح {step}): ", $"Parent Position (level {step}): "))
                + PName(current));
        }
        result.ResolvedPositionId = current;
        return await AddHoldersAsync(ctx, result, current, PName(current), employeeId, now, ct);
    }

    private static ManagerChainResult Fail(ManagerChainResult result, string code, string detail)
    {
        result.IssueCode = code; result.Detail = detail; result.Path.Add("✗ " + code); return result;
    }

    /// <summary>Who holds the position found at the end of the chain, or why nobody can act for it.</summary>
    private static async Task<ManagerChainResult> AddHoldersAsync(PEMSDbContext ctx, ManagerChainResult result, int positionId, string position, int employeeId,
        DateTime now, CancellationToken ct)
    {
        var all = await ctx.EmployeeAssignments.AsNoTracking().Where(a => a.PositionId == positionId && a.IsActive).ToListAsync(ct);
        var holders = all.Where(a => a.IsEffective(now)).Select(a => a.EmployeeId).Distinct().ToList();
        if (holders.Count == 0)
            return Fail(result, all.Count == 0 ? OrganizationIssueCodes.ParentPositionVacant : OrganizationIssueCodes.AssignmentExpired,
                all.Count == 0 ? T($"سمت «{position}» خالی است.", $"Position '{position}' is vacant.")
                    : T($"انتساب سمت «{position}» بیرون از دوره‌ی اعتبار آن است.", $"The assignment to '{position}' is outside its validity period."));

        var info = await ctx.Employees.AsNoTracking().Where(e => holders.Contains(e.EmployeeId)).Select(e => new { e.EmployeeId, e.IsActive }).ToListAsync(ct);
        var active = holders.Where(h => info.Any(i => i.EmployeeId == h && i.IsActive)).ToList();
        if (active.Count == 0)
            return Fail(result, OrganizationIssueCodes.HolderEmployeeInactive,
            T($"دارنده‌ی سمت «{position}» غیرفعال است.", $"The holder of '{position}' is inactive."));
        if (active.All(h => h == employeeId))
            return Fail(result, OrganizationIssueCodes.SelfManager,
            T("دارنده‌ی سمت مدیر خود همین کارمند است.", "The holder of the manager position is the employee themself."));

        result.HolderEmployeeIds.AddRange(active.Where(h => h != employeeId));
        const string holderFa = "دارنده‌ی سمت";
        result.Path.Add(T(holderFa, "Holder"));
        return result;
    }
}
