using Microsoft.EntityFrameworkCore;
using PEMS.Application.ActorResolution;
using PEMS.Domain.Entities;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>What is missing in the set-up of the active responsibilities: a position nobody holds, a holder without the right, a source without
/// persons.</summary>
public partial class EnterpriseActorResolver
{
    public async Task<IReadOnlyList<ActorDataQualityFinding>> GetDataQualityAsync(CancellationToken ct = default)
    {
        var now = _clock.GetLocalNow().LocalDateTime;
        var cfgs = await ctx.WorkflowActorResponsibilities.AsNoTracking().Include(x => x.Positions).Where(x => x.IsActive).ToListAsync(ct);
        var holders = await HoldersAsync(cfgs.Where(c => c.Kind == ActorResponsibilityKinds.PositionScope).SelectMany(c => c.Positions)
            .Select(p => p.PositionId), ct);
        var people = holders.Assignments.SelectMany(a => a).Select(a => a.EmployeeId).ToList();
        var employees = await LoadEmployeesAsync(people, ct);
        var roles = await RolesOfEmployeesAsync(people, ct);

        var findings = new List<ActorDataQualityFinding>();
        foreach (var c in cfgs)
        {
            void Add(string severity, string code, string message) => findings.Add(new ActorDataQualityFinding(severity, code, c.ResponsibilityKey, message));

            if (c.Kind != ActorResponsibilityKinds.PositionScope)
            {
                if (await sources.OfKindAsync(c.Kind, ct) is { } source) await CheckSourceAsync(source, c.ResponsibilityKey, Add, ct);
                continue;
            }
            if (c.Positions.Count == 0 && string.IsNullOrWhiteSpace(c.RoleName))
                Add("P1", "RESPONSIBILITY_WITHOUT_POSITION", T("هیچ سمت یا نقشی تنظیم نشده است.", "No position or role is configured."));
            if (c.SelectionStrategy == ActorSelectionStrategies.SingleActor && c.Positions.GroupBy(p => p.Priority).Any(g => g.Count() > 1))
                Add("P3", "AMBIGUOUS_SINGLE_ACTOR", T("در انتخاب تک‌نفره چند سمت اولویت یکسان دارند؛ برنده با شناسه‌ی کارمند تعیین می‌شود.",
                    "Several positions share the same priority under SingleActor; ties are broken by employee id."));
            foreach (var p in c.Positions) await CheckPositionAsync(c, p.PositionId, holders, employees, roles, now, Add);
        }
        return findings;
    }

    private async Task CheckPositionAsync(WorkflowActorResponsibility c, int position, Holders holders,
        Dictionary<int, EmpInfo> employees, Dictionary<int, List<string>> roles, DateTime now,
        Action<string, string, string> add)
    {
        var title = holders.Positions.GetValueOrDefault(position)?.Title;
        if (holders.Assignments[position].FirstOrDefault() is not { } holder)
        {
            add("P1", "POSITION_WITHOUT_EMPLOYEE", T($"سمت «{title}» انتساب فعال ندارد.", $"Position '{title}' has no active assignment."));
            return;
        }
        if (holder.EndDate < now) add("P2", "EXPIRED_ASSIGNMENT", T($"انتساب سمت «{title}» منقضی شده است.", $"The assignment to '{title}' has expired."));
        if (employees.GetValueOrDefault(holder.EmployeeId) is not { IsActive: true })
        {
            add("P1", "INACTIVE_ASSIGNED_EMPLOYEE", T($"دارنده‌ی سمت «{title}» غیرفعال است.", $"The holder of '{title}' is inactive."));
            return;
        }
        if (string.IsNullOrWhiteSpace(c.RequiredModule) || string.IsNullOrWhiteSpace(c.RequiredAction)) return;
        if (roles.GetValueOrDefault(holder.EmployeeId) is not { Count: > 0 } held
            || !await permissions.HasPermissionAsync(held, c.RequiredModule, c.RequiredAction))
            add("P2", "POSITION_WITHOUT_PERMISSION", T($"دارنده‌ی سمت «{title}» مجوز {c.RequiredModule}.{c.RequiredAction} را ندارد.",
                $"The holder of '{title}' lacks {c.RequiredModule}.{c.RequiredAction}."));
    }

    /// <summary>Nobody at all is the first finding of a source; the second is a group without a person, or, for a source without groups, that only one
    /// person is in it.</summary>
    private async Task CheckSourceAsync(PersonSource source, string key, Action<string, string, string> add, CancellationToken ct)
    {
        var rows = await sources.OfResponsibilityAsync(source, key, ct);
        if (rows.Count == 0) { add("P1", source.Word("emptyCode"), source.Word("empty")); return; }
        if (!source.Grouped)
        {
            if (rows.Select(r => r.Employee).Distinct().Count() == 1) add("P2", source.Word("fewCode"), source.Word("few"));
            return;
        }
        var total = await sources.GroupCountAsync(source, ct);
        var missing = total - rows.Select(r => r.Group).Distinct().Count();
        if (missing > 0) add("P2", source.Word("fewCode"), source.Word("few").Replace("{missing}", missing.ToString(), StringComparison.Ordinal)
            .Replace("{total}", total.ToString(), StringComparison.Ordinal));
    }
}
