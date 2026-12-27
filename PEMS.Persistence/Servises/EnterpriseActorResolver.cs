using Microsoft.EntityFrameworkCore;
using PEMS.Application.ActorResolution;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>
/// Enterprise Actor Resolver (مشترک بین همه‌ی گردش‌کارها). خط لوله‌ی قطعی:
///   مسئولیت (پیکربندی) ← کاندیدهای پایه (Position/Role/Manager/فیلد رکورد/منبع اشخاص) ←
///   حذف درخواست‌دهنده (SoD) ← کارمند فعال ← اعتبار تخصیص ← Scope سازمانی ← نقش ← مجوز ← راهبرد انتخاب.
/// هیچ‌جا از FirstOrDefault روی مجموعه‌ی نامرتب استفاده نمی‌شود؛ ترتیب انتخاب: Priority سمت، سپس EmployeeId.
/// این کلاس گردش‌کار را اجرا نمی‌کند و داده‌ی سازمانی را تغییر نمی‌دهد.
/// SCRUM-1415: a kind or a scope this class does not know itself is a model that says it is a source of persons (<see cref="PersonSources"/>), so no module
/// is named here.
/// </summary>
public partial class EnterpriseActorResolver(PEMSDbContext ctx, IRoleModuleActionService actions, PersonSources sources, TimeProvider? clock = null)
    : IEnterpriseActorResolver
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private sealed class Raw
    {
        public int EmployeeId { get; init; }
        public List<string> Reasons { get; } = new();
        public int Priority { get; set; } = int.MaxValue;
    }

    /// <summary>The persons found before the filters: the candidates, the ones already refused, and the ones shown only to explain why they are not among
    /// them.</summary>
    private sealed class Found
    {
        public Dictionary<int, Raw> Candidates { get; } = [];
        public List<(int Emp, string Code, string Detail)> Refused { get; } = [];
        public List<(int Emp, string Code, string Detail)> Informational { get; } = [];

        public void Add(int emp, string reason, int priority = int.MaxValue)
        {
            if (!Candidates.TryGetValue(emp, out var r)) Candidates[emp] = r = new Raw { EmployeeId = emp };
            if (!r.Reasons.Contains(reason)) r.Reasons.Add(reason);
            if (priority < r.Priority) r.Priority = priority;
        }
    }

    /// <summary>Why nobody can be looked for: the resolution ends with this state.</summary>
    private sealed record Stop(string State, string? Detail);

    private sealed record EmpInfo(int EmployeeId, string Name, bool IsActive, int DepartmentId, int DisciplineId);

    // ------------------------------------------------------------------ Resolve

    public async Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest req, CancellationToken ct = default)
    {
        var now = req.AsOf ?? _clock.GetLocalNow().LocalDateTime;
        var result = new ActorResolutionResult { ResponsibilityKey = req.ResponsibilityKey };

        var cfg = await ctx.WorkflowActorResponsibilities.AsNoTracking()
            .Include(x => x.Positions)
            .FirstOrDefaultAsync(x => x.ResponsibilityKey == req.ResponsibilityKey && x.IsActive, ct);
        if (cfg == null)
        {
            result.State = ActorResolutionStates.NoConfiguration;
            result.Detail = T("برای این کلید تنظیم مسئولیت فعالی وجود ندارد.", "No active responsibility configuration exists for this key.");
            return result;
        }
        result.Strategy = cfg.SelectionStrategy;

        var found = new Found();
        var stop = cfg.Kind switch
        {
            ActorResponsibilityKinds.RequesterManager => await FromManagersAsync(cfg, req, now, found, result, ct),
            ActorResponsibilityKinds.PositionScope => await FromPositionsAsync(cfg, now, found, ct),
            ActorResponsibilityKinds.RecordField => await FromRecordFieldAsync(cfg, req, found, ct),
            _ => await FromSourceAsync(cfg, req, now, found, ct),
        };
        if (stop is null) await ApplyFiltersAsync(cfg, req, found, result, ct);
        else (result.State, result.Detail) = (stop.State, stop.Detail);
        return result;
    }

    // ------------------------------------------------------------------ Where the persons come from

    private async Task<Stop?> FromPositionsAsync(WorkflowActorResponsibility cfg, DateTime now, Found found, CancellationToken ct)
    {
        if (cfg.Positions.Count > 0)
        {
            var priorities = cfg.Positions.GroupBy(p => p.PositionId).ToDictionary(g => g.Key, g => g.Min(p => p.Priority));
            var holders = await HoldersAsync(priorities.Keys, ct);
            foreach (var (position, priority) in priorities.OrderBy(p => p.Key)) holders.AddTo(found, position, priority, now, "");
            return null;
        }
        if (string.IsNullOrWhiteSpace(cfg.RoleName))
            return new(ActorResolutionStates.NoConfiguration, T("نه سمتی تنظیم شده است و نه نقشی.", "Neither a position nor a role is configured."));
        foreach (var e in await EmployeesInRoleAsync(cfg.RoleName, ct)) found.Add(e, "Role:" + cfg.RoleName);
        return null;
    }

    /// <summary>SCRUM-1019: the record's user field (fact record.{field}, given by the record facts provider) names the user; the user's employee is the
    /// one candidate.</summary>
    private async Task<Stop?> FromRecordFieldAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, Found found, CancellationToken ct)
    {
        const string prefix = "record-field.";
        var field = cfg.ResponsibilityKey.StartsWith(prefix, StringComparison.Ordinal) ? cfg.ResponsibilityKey[prefix.Length..] : "";
        if (field.Length == 0)
            return new(ActorResolutionStates.NoEligibleActor,
                T("کلید مسئولیتِ فیلد رکورد نام فیلدی را نمی‌گوید.", "The record-field responsibility key does not name a field."));
        var userName = req.Context.GetValueOrDefault("record." + field);
        if (string.IsNullOrWhiteSpace(userName))
            return new(ActorResolutionStates.NoEligibleActor, T($"فیلد «{field}» رکورد کاربری را نام نمی‌برد.", $"The record field '{field}' names no user."));
        if (await ctx.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct) is not int emp)
            return new(ActorResolutionStates.NoEligibleActor,
                T($"کاربر فیلد «{field}» رکورد به کارمندی وصل نیست.", $"The user named in the record field '{field}' has no employee."));
        found.Add(emp, "RecordField:" + field);
        return null;
    }

    /// <summary>The rows of the model that is the source of this kind: all of the responsibility, or those of the record's group (the first fact whose
    /// group has a valid row decides).</summary>
    private async Task<Stop?> FromSourceAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, DateTime now, Found found, CancellationToken ct)
    {
        if (await sources.OfKindAsync(cfg.Kind, ct) is not { } source)
            return new(ActorResolutionStates.NoConfiguration, T("نوع مسئولیت شناخته‌شده نیست.", "Unknown responsibility kind."));
        var all = await sources.OfResponsibilityAsync(source, cfg.ResponsibilityKey, ct);
        var rows = all.Where(r => r.ValidAt(now)).ToList();
        if (source.Grouped)
        {
            var groups = source.Facts.Select(f => int.TryParse(req.Context.GetValueOrDefault(f), out var g) ? g : (int?)null)
                .Where(g => g is not null).ToList();
            if (groups.Count == 0) return new(ActorResolutionStates.NoEligibleActor, source.Word("noGroup"));
            var decides = groups.FirstOrDefault(g => rows.Any(r => r.Group == g));
            rows = rows.Where(r => decides is not null && r.Group == decides).ToList();
        }
        if (rows.Count == 0)
            return all.Count > 0 && source.Grouped ? new(source.Word("otherState"), source.Word("notCovered"))
                : new(ActorResolutionStates.NoConfiguration, source.Word("none"));

        var holders = await HoldersAsync(all.Select(r => r.Position).OfType<int>(), ct);
        foreach (var row in rows.OrderBy(r => r.Priority).ThenBy(r => r.Id))
        {
            if (row.Employee is { } employee) found.Add(employee, source.Word("employee"), row.Priority);
            if (row.Position is { } position) holders.AddTo(found, position, row.Priority, now, source.Word("position"));
        }

        // اطلاعات تشخیصی: مسئولان گروه‌های دیگر (برای مدیر روشن شود چرا واجد نیستند)
        foreach (var row in all.Where(r => source.Grouped && r.Group != rows[0].Group))
        {
            var named = new List<int>();
            if (row.Employee is { } employee) named.Add(employee);
            if (row.Position is { } position) named.AddRange(holders.Of(position));
            foreach (var e in named.Distinct().Where(e => !found.Candidates.ContainsKey(e) && found.Informational.All(i => i.Emp != e)))
                found.Informational.Add((e, source.Word("otherState"), source.Word("other")
                    .Replace("{group}", row.Group?.ToString(), StringComparison.Ordinal)));
        }
        return null;
    }

    /// <summary>
    /// مدیر مستقیم/مافوق فقط از سلسله‌مراتب سازمانی: درخواست‌دهنده ← سمت اصلیِ معتبر ← ParentPosition ← دارنده‌ی معتبر.
    /// بدون میان‌بر مدیرعامل، بدون Admin/Department/Team Supervisor/اولین مدیر موجود. هر شکستِ ساختاری = ORGANIZATION_RESOLUTION_REQUIRED
    /// با کد مشکل و مسیر قابل‌توضیح. سطح ۲ (Superior) = ParentPosition ِ ParentPosition.
    /// </summary>
    private async Task<Stop?> FromManagersAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, DateTime now, Found found,
        ActorResolutionResult result, CancellationToken ct)
    {
        var level = cfg.ManagerLevel is >= 2 ? cfg.ManagerLevel.Value : 1;
        var chain = await OrganizationManagerChain.WalkAsync(ctx, req.RequesterEmployeeId, level, now, ct);

        result.RequesterPositionId = chain.RequesterPositionId;
        result.ResolvedPositionId = chain.ResolvedPositionId;
        result.ResolutionPath.AddRange(chain.Path);

        if (chain.NoSuperior)
        {
            // مافوقِ مستقیم ریشه است ⇒ مافوق بالاتر وجود ندارد (فرض مستند) و مرحله‌ی «Superior» لازم نیست
            result.SkipReason = "NoSuperiorManager";
            return new(ActorResolutionStates.NotApplicable, null);
        }
        if (chain.IssueCode != null)
        {
            result.OrganizationIssue = chain.IssueCode;
            return new(ActorResolutionStates.OrganizationResolutionRequired, chain.Detail);
        }
        foreach (var h in chain.HolderEmployeeIds) found.Add(h, level == 1 ? "DirectManager" : "SuperiorManager");
        return null;
    }

    // ------------------------------------------------------------------ Filters + selection

    private async Task ApplyFiltersAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, Found found,
        ActorResolutionResult result, CancellationToken ct)
    {
        var emps = await LoadEmployeesAsync(found.Candidates.Keys.Concat(found.Refused.Concat(found.Informational).Select(x => x.Emp)), ct);
        string Name(int id) => emps.TryGetValue(id, out var e) ? e.Name : $"#{id}";

        var (inScope, problem) = await ScopeAsync(cfg, ct);
        if (inScope is null)
        {
            result.State = ActorResolutionStates.NoConfiguration;
            result.Detail = problem;
            return;
        }

        var excluded = found.Refused.ToList();
        var survivors = new List<Raw>();
        var roleMap = await RolesOfEmployeesAsync(found.Candidates.Keys, ct);
        foreach (var c in found.Candidates.Values.OrderBy(r => r.EmployeeId))
        {
            var refusal = await RefusalAsync(cfg, req, c.EmployeeId, emps.GetValueOrDefault(c.EmployeeId), inScope,
                roleMap.GetValueOrDefault(c.EmployeeId) ?? [], ct);
            if (refusal is { } r) excluded.Add((c.EmployeeId, r.Code, r.Detail));
            else survivors.Add(c);
        }

        foreach (var s in survivors)
            result.Candidates.Add(new ActorCandidate(s.EmployeeId, Name(s.EmployeeId), string.Join("; ", s.Reasons)));

        // ---- انتخاب قطعی
        var selected = cfg.SelectionStrategy == ActorSelectionStrategies.SingleActor ? survivors.OrderBy(s => s.Priority)
            .ThenBy(s => s.EmployeeId).Take(1) : survivors;
        result.SelectedEmployeeIds.AddRange(selected.Select(s => s.EmployeeId));

        foreach (var (emp, code, detail) in excluded.Concat(found.Informational))
            result.Excluded.Add(new ActorExclusion(emp, Name(emp), code, detail));

        // ---- وضعیت تشخیصی
        if (survivors.Count > 0)
        {
            result.State = survivors.Count == 1 ? ActorResolutionStates.Resolved : ActorResolutionStates.MultipleEligibleActors;
            return;
        }
        var codes = (excluded.Count == 0 ? found.Informational : excluded).Select(e => e.Code).Distinct().ToList();
        result.State = codes.Count == 1 ? codes[0] : ActorResolutionStates.NoEligibleActor;
        result.Detail ??= excluded.Count == 0 ? T("اکنون کسی این مسئولیت را ندارد.", "Nobody currently holds this responsibility.") : null;
    }

    /// <summary>Why a candidate may not take the step; null when they may.</summary>
    private async Task<(string Code, string Detail)?> RefusalAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, int id, EmpInfo? emp,
        Func<EmpInfo, bool> inScope,
        List<string> roles, CancellationToken ct)
    {
        if (id == req.RequesterEmployeeId)
            return (ActorResolutionStates.RequesterOnly,
                T("تفکیک وظایف: درخواست‌دهنده نمی‌تواند روی درخواست خودش اقدام کند.", "Separation of duties: the requester cannot act on their own request."));
        if (emp is not { IsActive: true }) return (ActorResolutionStates.InactiveActor, T("کارمند غیرفعال است.", "Employee is inactive."));
        if (!inScope(emp)) return (ActorResolutionStates.WrongOrganizationScope,
            T($"بیرون از محدوده‌ی لازم ({cfg.ScopeType}) است.", $"Outside the required {cfg.ScopeType} scope."));
        if (!string.IsNullOrWhiteSpace(cfg.RoleName) && !roles.Contains(cfg.RoleName, StringComparer.OrdinalIgnoreCase))
            return (ActorResolutionStates.MissingPermission, T($"نقش «{cfg.RoleName}» را ندارد.", $"Does not hold role '{cfg.RoleName}'."));
        if (string.IsNullOrWhiteSpace(cfg.RequiredModule) || string.IsNullOrWhiteSpace(cfg.RequiredAction)) return null;
        if (roles.Count == 0) return (ActorResolutionStates.MissingPermission, T("کارمند حساب کاربری یا نقش ندارد.", "Employee has no user account/roles."));
        return await actions.HasActionAsync(roles, cfg.RequiredModule, cfg.RequiredAction) ? null
            : (ActorResolutionStates.MissingPermission,
                T($"مجوز {cfg.RequiredModule}.{cfg.RequiredAction} را ندارد.", $"Lacks permission {cfg.RequiredModule}.{cfg.RequiredAction}."));
    }

    /// <summary>Who belongs to the scope of the responsibility: by the employee's own department or discipline, else by the model that is the source of
    /// that scope. No answer: the scope cannot be read, and nobody passes.</summary>
    private async Task<(Func<EmpInfo, bool>? Holds, string? Problem)> ScopeAsync(WorkflowActorResponsibility cfg, CancellationToken ct)
    {
        if (cfg.ScopeType == ActorResponsibilityScopes.None) return (_ => true, null);
        var ids = ParseIds(cfg.ScopeValue);
        if (ids.Count == 0) return (null, T("نوع محدوده بدون مقدار محدوده تنظیم شده است.", "A scope type is configured without a scope value."));
        if (cfg.ScopeType == ActorResponsibilityScopes.Department) return (e => ids.Contains(e.DepartmentId), null);
        if (cfg.ScopeType == ActorResponsibilityScopes.Discipline) return (e => ids.Contains(e.DisciplineId), null);
        if (await sources.InScopeAsync(cfg.ScopeType, ids, ct) is not { } rows)
            return (null, T($"هیچ مدلی نمی‌گوید چه کسی در محدوده‌ی «{cfg.ScopeType}» است.", $"No model says who belongs to the scope '{cfg.ScopeType}'."));
        var employees = rows.Select(r => r.Employee).OfType<int>().ToHashSet();
        var disciplines = rows.Select(r => r.Discipline).OfType<int>().ToHashSet();
        return (e => employees.Contains(e.EmployeeId) || disciplines.Contains(e.DisciplineId), null);
    }

    // ------------------------------------------------------------------ Loaders

    private sealed record PositionInfo(string Title, bool IsActive);

    /// <summary>The active assignments of some positions, read once.</summary>
    private sealed record Holders(IReadOnlyDictionary<int, PositionInfo> Positions, ILookup<int, EmployeeAssignment> Assignments)
    {
        public IEnumerable<int> Of(int position) => Assignments[position].Select(a => a.EmployeeId);

        public void AddTo(Found found, int position, int priority, DateTime now, string reasonPrefix)
        {
            var info = Positions.GetValueOrDefault(position);
            foreach (var a in Assignments[position])
            {
                if (info is not { IsActive: true })
                    found.Refused.Add((a.EmployeeId, ActorResolutionStates.InactiveActor,
                    T($"سمت «{info?.Title}» غیرفعال است.", $"Position '{info?.Title}' is inactive.")));
                else if (a.StartDate > now || a.EndDate < now)
                    found.Refused.Add((a.EmployeeId, ActorResolutionStates.InactiveActor,
                    T($"انتساب سمت «{info.Title}» بیرون از دوره‌ی اعتبار آن است.", $"Assignment to '{info.Title}' is outside its validity period.")));
                else found.Add(a.EmployeeId, $"{reasonPrefix}Position:{info.Title}", priority);
            }
        }
    }

    private async Task<Holders> HoldersAsync(IEnumerable<int> positions, CancellationToken ct)
    {
        var ids = positions.Distinct().ToList();
        var infos = await ctx.Positions.AsNoTracking().Where(p => ids.Contains(p.PositionId))
            .ToDictionaryAsync(p => p.PositionId, p => new PositionInfo(p.Title, p.IsActive), ct);
        var assignments = await ctx.EmployeeAssignments.AsNoTracking().Where(a => ids.Contains(a.PositionId) && a.IsActive)
            .OrderBy(a => a.EmployeeAssignmentId).ToListAsync(ct);
        return new(infos, assignments.ToLookup(a => a.PositionId));
    }

    private async Task<List<int>> EmployeesInRoleAsync(string role, CancellationToken ct)
    {
        var q = from ur in ctx.UserRoles
                join r in ctx.Roles on ur.RoleId equals r.Id
                join u in ctx.Users on ur.UserId equals u.Id
                where r.Name == role && u.EmployeeId != null
                select u.EmployeeId!.Value;
        return await q.Distinct().ToListAsync(ct);
    }

    private async Task<Dictionary<int, List<string>>> RolesOfEmployeesAsync(IEnumerable<int> employeeIds, CancellationToken ct)
    {
        var ids = employeeIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<int, List<string>>();
        var rows = await (from u in ctx.Users
                          join ur in ctx.UserRoles on u.Id equals ur.UserId
                          join r in ctx.Roles on ur.RoleId equals r.Id
                          where u.EmployeeId != null && ids.Contains(u.EmployeeId.Value)
                          select new { Emp = u.EmployeeId!.Value, Role = r.Name! }).ToListAsync(ct);
        return rows.GroupBy(x => x.Emp).ToDictionary(g => g.Key, g => g.Select(x => x.Role).Distinct().ToList());
    }

    private async Task<Dictionary<int, EmpInfo>> LoadEmployeesAsync(IEnumerable<int> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return (await ctx.Employees.AsNoTracking().Where(e => list.Contains(e.EmployeeId))
                .Select(e => new { e.EmployeeId, e.FirstName, e.LastName, e.IsActive, e.DepartmentId, e.DisciplineId }).ToListAsync(ct))
            .ToDictionary(e => e.EmployeeId, e => new EmpInfo(e.EmployeeId, (e.FirstName + " " + e.LastName).Trim(), e.IsActive,
                e.DepartmentId, e.DisciplineId));
    }

    private static HashSet<int> ParseIds(string? csv) =>
        (csv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var n) ? (int?)n : null).Where(n => n.HasValue).Select(n => n!.Value).ToHashSet();
}
