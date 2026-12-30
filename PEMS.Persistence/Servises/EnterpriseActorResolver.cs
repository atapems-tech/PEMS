using Microsoft.EntityFrameworkCore;
using PEMS.Application.ActorResolution;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>Finds who may act, for all workflows, always in this order: the configured responsibility, the candidates (position, role, manager, field of the
/// record, source of persons), without the requester (separation of duties), active employee, valid assignment, scope, role, permission, and the way to choose.
/// It never takes the first of an unsorted set: the order is the priority of the position, then EmployeeId. It runs no workflow and changes no data. A kind
/// or a scope this class does not know itself is a model that says it is a source of persons (<see cref="PersonSources"/>), so no module is named
/// here.</summary>
public partial class EnterpriseActorResolver(PEMSDbContext ctx, IPermissionService permissions, PersonSources sources)
    : IEnterpriseActorResolver
{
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

    private sealed record Stop(string State, string? Detail);

    private sealed record EmpInfo(int EmployeeId, string Name, bool IsActive, int DepartmentId, int DisciplineId);

    public async Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest req, CancellationToken ct = default)
    {
        var now = req.AsOf ?? Clock.Now;
        var result = new ActorResolutionResult { ResponsibilityKey = req.ResponsibilityKey };

        var cfg = await ctx.WorkflowActorResponsibilities.AsNoTracking()
            .Include(x => x.Positions)
            .FirstOrDefaultAsync(x => x.ResponsibilityKey == req.ResponsibilityKey && x.IsActive, ct);
        if (cfg == null)
        {
            result.State = ActorResolutionStates.NoConfiguration;
            result.Detail = Say("organization.noActiveResponsibilityConfigurationExists");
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
            return new(ActorResolutionStates.NoConfiguration, Say("organization.neitherPositionNorRoleConfigured"));
        foreach (var e in await EmployeesInRoleAsync(cfg.RoleName, ct)) found.Add(e, "Role:" + cfg.RoleName);
        return null;
    }

    /// <summary>The record's user field (fact record.{field}, given by the record facts provider) names the user; the user's employee is the one
    /// candidate.</summary>
    private async Task<Stop?> FromRecordFieldAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, Found found, CancellationToken ct)
    {
        const string prefix = "record-field.";
        var field = cfg.ResponsibilityKey.StartsWith(prefix, StringComparison.Ordinal) ? cfg.ResponsibilityKey[prefix.Length..] : "";
        if (field.Length == 0)
            return new(ActorResolutionStates.NoEligibleActor,
                Say("organization.responsibilityWithoutField"));
        var userName = req.Context.GetValueOrDefault("record." + field);
        if (string.IsNullOrWhiteSpace(userName))
            return new(ActorResolutionStates.NoEligibleActor, Say("organization.recordFieldNamesNoUser", field));
        if (await ctx.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct) is not int emp)
            return new(ActorResolutionStates.NoEligibleActor,
                Say("organization.userNamedRecordFieldNo", field));
        found.Add(emp, "RecordField:" + field);
        return null;
    }

    /// <summary>The rows of the model that is the source of this kind: all of the responsibility, or those of the record's group (the first fact whose
    /// group has a valid row decides).</summary>
    private async Task<Stop?> FromSourceAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, DateTime now, Found found, CancellationToken ct)
    {
        if (await sources.OfKindAsync(cfg.Kind, ct) is not { } source)
            return new(ActorResolutionStates.NoConfiguration, Say("organization.unknownResponsibilityKind"));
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

    /// <summary>The manager comes only from the position tree: requester, valid primary position, parent position, valid holder. There is no short cut to the
    /// CEO, an administrator, a department, a team supervisor or the first manager found. A fault in the structure gives ORGANIZATION_RESOLUTION_REQUIRED
    /// with its code and path. Level 2 (superior) is the parent of the parent position.</summary>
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

        var selected = cfg.SelectionStrategy == ActorSelectionStrategies.SingleActor ? survivors.OrderBy(s => s.Priority)
            .ThenBy(s => s.EmployeeId).Take(1) : survivors;
        result.SelectedEmployeeIds.AddRange(selected.Select(s => s.EmployeeId));

        foreach (var (emp, code, detail) in excluded.Concat(found.Informational))
            result.Excluded.Add(new ActorExclusion(emp, Name(emp), code, detail));

        if (survivors.Count > 0)
        {
            result.State = survivors.Count == 1 ? ActorResolutionStates.Resolved : ActorResolutionStates.MultipleEligibleActors;
            return;
        }
        var codes = (excluded.Count == 0 ? found.Informational : excluded).Select(e => e.Code).Distinct().ToList();
        result.State = codes.Count == 1 ? codes[0] : ActorResolutionStates.NoEligibleActor;
        result.Detail ??= excluded.Count == 0 ? Say("organization.nobodyCurrentlyHoldsResponsibility") : null;
    }

    /// <summary>Why a candidate may not take the step; null when they may.</summary>
    private async Task<(string Code, string Detail)?> RefusalAsync(WorkflowActorResponsibility cfg, ActorResolutionRequest req, int id, EmpInfo? emp,
        Func<EmpInfo, bool> inScope,
        List<string> roles, CancellationToken ct)
    {
        if (id == req.RequesterEmployeeId)
            return (ActorResolutionStates.RequesterOnly,
                Say("organization.separationDutiesRequesterCannotAct"));
        if (emp is not { IsActive: true }) return (ActorResolutionStates.InactiveActor, Say("organization.employeeInactive"));
        if (!inScope(emp)) return (ActorResolutionStates.WrongOrganizationScope,
            Say("organization.outsideRequiredScope", cfg.ScopeType));
        if (!string.IsNullOrWhiteSpace(cfg.RoleName) && !roles.Contains(cfg.RoleName, StringComparer.OrdinalIgnoreCase))
            return (ActorResolutionStates.MissingPermission, Say("organization.doesNotHoldRole", cfg.RoleName));
        if (string.IsNullOrWhiteSpace(cfg.RequiredModule) || string.IsNullOrWhiteSpace(cfg.RequiredAction)) return null;
        if (roles.Count == 0) return (ActorResolutionStates.MissingPermission, Say("organization.employeeNoUserAccountRoles"));
        return await permissions.HasPermissionAsync(roles, cfg.RequiredModule, cfg.RequiredAction) ? null
            : (ActorResolutionStates.MissingPermission,
                Say("organization.lacksPermission", cfg.RequiredModule, cfg.RequiredAction));
    }

    /// <summary>Who belongs to the scope of the responsibility: by the employee's own department or discipline, else by the model that is the source of
    /// that scope. No answer: the scope cannot be read, and nobody passes.</summary>
    private async Task<(Func<EmpInfo, bool>? Holds, string? Problem)> ScopeAsync(WorkflowActorResponsibility cfg, CancellationToken ct)
    {
        if (cfg.ScopeType == ActorResponsibilityScopes.None) return (_ => true, null);
        var ids = ParseIds(cfg.ScopeValue);
        if (ids.Count == 0) return (null, Say("organization.scopeTypeConfiguredWithoutScope"));
        if (cfg.ScopeType == ActorResponsibilityScopes.Department) return (e => ids.Contains(e.DepartmentId), null);
        if (cfg.ScopeType == ActorResponsibilityScopes.Discipline) return (e => ids.Contains(e.DisciplineId), null);
        if (await sources.InScopeAsync(cfg.ScopeType, ids, ct) is not { } rows)
            return (null, Say("organization.noModelSaysWhoBelongs", cfg.ScopeType));
        var employees = rows.Select(r => r.Employee).OfType<int>().ToHashSet();
        var disciplines = rows.Select(r => r.Discipline).OfType<int>().ToHashSet();
        return (e => employees.Contains(e.EmployeeId) || disciplines.Contains(e.DisciplineId), null);
    }

    private sealed record PositionInfo(string Title, bool IsActive);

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
                    Say("organization.positionInactive", info?.Title)));
                else if (a.StartDate > now || a.EndDate < now)
                    found.Refused.Add((a.EmployeeId, ActorResolutionStates.InactiveActor,
                    Say("organization.assignmentNotValidNow", info.Title)));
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
