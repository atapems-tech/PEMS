using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Services;

/// <summary>A role of somebody: no <paramref name="Id"/> when no such role is stored; the scope it was given in only when the user is known.</summary>
public sealed record HeldRole(int? Id, string Name, string? Scope = null, string? ScopeValue = null);

/// <summary>The one rule that says who may do what. Every question about a right is answered here; the callers differ only in what they know: the roles of a
/// cookie have no scope, those of a known user do.</summary>
public static class AccessRule
{
    // Names in code on purpose, not a flag of the definition: the rule holds also for a right with no stored row, and nobody may switch it off by an edit.
    private static readonly string[] IndependentApprovals = ["ProcurementPackage", "Tender", "PurchaseOrder", "Contracts"];

    /// <summary>The rights even the administrator holds only by a grant of their own: the emergency override, and the approvals another person has to
    /// give. No installation grants them to the administrator.</summary>
    public static bool RequiresExplicitGrant(string resource, string action)
        => action == "Approve" ? IndependentApprovals.Contains(resource) : (resource, action) == ("ExecutionGate", "EmergencyOverride");

    /// <summary>The answer for an administrator, or null when the grants decide.</summary>
    public static AccessDecision? Administrator(IEnumerable<string> roles, string resource, string action)
        => !RequiresExplicitGrant(resource, action) && roles.Contains(SystemRoles.SystemAdmin)
            ? AccessDecision.Allow(SystemRoles.SystemAdmin, Say("access.systemadminBypass")) : null;

    /// <summary>May somebody with these <paramref name="roles"/> do it? <paramref name="right"/> is the name of the right, null when none is defined;
    /// <paramref name="holders"/> are the roles it is granted to. A role given in a scope counts only when <paramref name="context"/> names that
    /// scope.</summary>
    public static AccessDecision Decide(string resource, string action, string? right, IReadOnlyCollection<HeldRole> roles, IEnumerable<int> holders,
        IDictionary<string, string>? context = null)
    {
        if (Administrator(roles.Select(r => r.Name), resource, action) is { } always) return always;
        if (right is null) return Refuse(Say("access.noPermissionDefined", resource, action));
        if (roles.Count == 0) return Refuse(Say("access.userNoRole"));
        if (roles.All(r => r.Id is null)) return Refuse(Say("access.noneRolesUserKnown"));
        var granted = roles.Where(r => r.Id is { } id && holders.Contains(id)).ToList();
        if (granted.Count == 0)
            return Refuse(Say("access.noneRolesUserPermission", right));
        if (granted.Find(InScope) is not { } role)
            return AccessDecision.Deny(AccessDecisionReason.DeniedByScope,
                Say("access.rolesUserPermissionOnlyScope", right));
        return AccessDecision.Allow(role.Name, role.Scope is null ? Say("access.throughRole", role.Name)
            : Say("access.throughRoleScope", role.Name, role.Scope), role.Scope, role.ScopeValue);

        bool InScope(HeldRole r) => r.Scope is null or "Global"
            || context is not null && context.TryGetValue(r.Scope, out var asked) && string.Equals(asked, r.ScopeValue, StringComparison.OrdinalIgnoreCase);
        static AccessDecision Refuse(string why) => AccessDecision.Deny(AccessDecisionReason.DeniedByRole, why);
    }

    /// <summary>The users a right was given to through a role, for a list of people, a notification or a rule about another person. The administrator is one of
    /// them only by a grant: who may do everything is not meant by "those who approve".</summary>
    public static IQueryable<int> Holders(PEMSDbContext db, string? right)
        => db.UserRoles.Where(ur => db.RolePermissionGrants.Any(g => g.RoleId == ur.RoleId && g.IsActive && g.Permission!.IsActive
            && g.Permission.Name == right)).Select(ur => ur.UserId);

    /// <summary>The roles of these <paramref name="names"/>, the stored ones first.</summary>
    internal static async Task<List<HeldRole>> RolesAsync(PEMSDbContext db, IEnumerable<string> names, CancellationToken ct = default)
    {
        var asked = names.Distinct().ToList();
        var stored = (await db.Roles.AsNoTracking().Where(r => r.Name != null && asked.Contains(r.Name)).Select(r => new { r.Id, r.Name }).ToListAsync(ct))
            .ToDictionary(r => r.Name!, r => r.Id, StringComparer.OrdinalIgnoreCase);
        return asked.Select(name => new HeldRole(stored.TryGetValue(name, out var id) ? id : null, name)).OrderBy(r => r.Id ?? int.MaxValue).ToList();
    }
}
