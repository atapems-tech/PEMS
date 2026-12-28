using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>Reads what <see cref="AccessRule"/> decides on: the roles of a cookie (no scope, no segregation of duties), or those of a known user, whose
/// decision is also written to the audit.</summary>
public class AccessControlService(PEMSDbContext context, TimeProvider? clock = null) : IAccessControlService
{
    private DateTime Now => (clock ?? TimeProvider.System).GetLocalNow().LocalDateTime;

    public async Task<AccessDecision> AuthorizeForRolesAsync(IEnumerable<string> roles, string resourceName, string actionName)
    {
        var names = roles.ToList();
        return AccessRule.Administrator(names, resourceName, actionName)
            ?? (await AuthorizeForRolesAsync(names, [await PermissionAsync(resourceName, actionName)]))[0];
    }

    /// <summary>The decision on many permissions at once, in the order given, with two reads for all of them.</summary>
    public async Task<IReadOnlyList<AccessDecision>> AuthorizeForRolesAsync(IReadOnlyCollection<string> roles, IReadOnlyCollection<Permission> permissions)
        => await DecideAsync(await AccessRule.RolesAsync(context, roles), permissions);

    public async Task<AccessDecision> AuthorizeAsync(AccessControlRequest request)
    {
        var roles = await RolesOfAsync(request.UserId);
        var decision = AccessRule.Administrator(roles.Select(r => r.Name), request.ResourceName, request.ActionName);
        if (decision is null)
        {
            var permission = await PermissionAsync(request.ResourceName, request.ActionName);
            decision = (await DecideAsync(roles, [permission], request.Context))[0];
            if (decision.Allowed && !string.IsNullOrWhiteSpace(request.ResourceId))
                decision = await DutyConflictAsync(request.UserId, permission, request.ResourceId) ?? decision;
        }
        await RecordAsync(request.UserId, request.ResourceName, request.ActionName, request.ResourceId, request.IpAddress, decision);
        return decision;
    }

    public Task RecordDenialAsync(int? userId, string resourceName, string actionName, string? resourceId, string? ipAddress,
        AccessDecisionReason reason, string detail)
        => reason == AccessDecisionReason.Allow ? throw new ArgumentException("RecordDenialAsync only records denials.", nameof(reason))
            : RecordAsync(userId, resourceName, actionName, resourceId, ipAddress, AccessDecision.Deny(reason, detail));

    private Task RecordAsync(int? userId, string resource, string action, string? resourceId, string? ipAddress, AccessDecision decision)
    {
        context.AuthorizationAuditLogs.Add(new AuthorizationAuditLog
        {
            UserId = userId, ResourceName = resource, ActionName = action, ResourceId = resourceId, ScopeType = decision.MatchedScopeType,
            ScopeValue = decision.MatchedScopeValue, Decision = decision.Reason.ToString(), Reason = decision.Detail, IpAddress = ipAddress, Timestamp = Now
        });
        return context.SaveChangesAsync();
    }

    /// <summary>The permission; where none is defined one that is switched off, which means the same.</summary>
    private async Task<Permission> PermissionAsync(string resource, string action)
        => await context.Permissions.FirstOrDefaultAsync(p => p.ResourceName == resource && p.ActionName == action && p.IsActive)
            ?? new Permission { ResourceName = resource, ActionName = action, IsActive = false };

    private async Task<IReadOnlyList<AccessDecision>> DecideAsync(IReadOnlyCollection<HeldRole> roles, IReadOnlyCollection<Permission> permissions,
        IDictionary<string, string>? scopes = null)
    {
        var ids = roles.Select(r => r.Id).OfType<int>().Distinct().ToList();
        var only = permissions.Count == 1 ? permissions.First().PermissionId : (int?)null;
        var holders = (ids.Count == 0 ? [] : await context.RolePermissionGrants
            .Where(g => g.IsActive && ids.Contains(g.RoleId) && (only == null || g.PermissionId == only))
            .Select(g => new { g.PermissionId, g.RoleId }).ToListAsync()).ToLookup(g => g.PermissionId, g => g.RoleId);
        return permissions.Select(p => AccessRule.Decide(p.ResourceName, p.ActionName, p.IsActive ? p.Name : null, roles, holders[p.PermissionId], scopes))
            .ToList();
    }

    /// <summary>The refusal when this user already did, on this very record, what a separation-of-duties policy keeps apart from the permission; else
    /// null.</summary>
    private async Task<AccessDecision?> DutyConflictAsync(int userId, Permission permission, string resourceId)
    {
        var id = permission.PermissionId;
        var apart = (await context.SoDPolicies.Include(p => p.PermissionA).Include(p => p.PermissionB)
            .Where(p => p.IsActive && (p.PermissionAId == id || p.PermissionBId == id)).ToListAsync())
            .Select(p => p.PermissionAId == id ? p.PermissionB : p.PermissionA).OfType<Permission>().ToList();
        if (apart.Count == 0) return null;
        var done = (await context.AuthorizationAuditLogs
            .Where(a => a.UserId == userId && a.ResourceId == resourceId && a.Decision == nameof(AccessDecisionReason.Allow))
            .Select(a => new { a.ResourceName, a.ActionName }).Distinct().ToListAsync())
            .Select(a => a.ResourceName + "." + a.ActionName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return apart.Find(p => done.Contains(p.ResourceName + "." + p.ActionName)) is not { } other ? null
            : AccessDecision.Deny(AccessDecisionReason.DeniedBySoD,
                T($"طبق سیاست تفکیک وظایف، کاربری که «{other.Name}» را روی این رکورد انجام داده ",
                    $"Under the separation-of-duties policy a user who did \"{other.Name}\" on this record ")
                + T($"نمی‌تواند «{permission.Name}» را هم روی همان رکورد انجام دهد.", $"may not also do \"{permission.Name}\" on it."));
    }

    /// <summary>The roles of the account, then the assignments that count now.</summary>
    private async Task<List<HeldRole>> RolesOfAsync(int userId)
    {
        var direct = await (from held in context.UserRoles
                            where held.UserId == userId
                            join role in context.Roles on held.RoleId equals role.Id
                            select new HeldRole(role.Id, role.Name!, "Global", null)).ToListAsync();
        var now = Now;
        var assigned = await (from given in context.RoleAssignments
                              where given.UserId == userId && given.IsActive && (given.EffectiveFrom == null || given.EffectiveFrom <= now)
                                  && (given.EffectiveTo == null || given.EffectiveTo >= now)
                              join role in context.Roles on given.RoleId equals role.Id
                              select new HeldRole(role.Id, role.Name!, given.ScopeType, given.ScopeValue)).ToListAsync();
        return [.. direct, .. assigned];
    }
}
