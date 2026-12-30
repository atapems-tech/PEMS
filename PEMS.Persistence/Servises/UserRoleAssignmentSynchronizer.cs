using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>Every row of AspNetUserRoles has a mirror: a role assignment that is direct, global and without dates. This service keeps that true whenever roles
/// change, not only at start.</summary>
public class UserRoleAssignmentSynchronizer : IUserRoleAssignmentSynchronizer
{
    public const string MirrorReason = "IdentityRoleMirror";
    private readonly PEMSDbContext _ctx;

    public UserRoleAssignmentSynchronizer(PEMSDbContext ctx) => _ctx = ctx;

    /// <summary>A mirror: direct, global, without ScopeValue and dates (an empty Reason is from the old seeder, else IdentityRoleMirror).</summary>
    private static bool IsMirror(RoleAssignment a) =>
        a.AssignmentType == "Direct" && a.ScopeType == "Global" && a.ScopeValue == null
        && a.EffectiveFrom == null && a.EffectiveTo == null && a.DelegatedByUserId == null
        && (a.Reason == null || a.Reason == MirrorReason);

    public async Task<int> SyncAsync(int userId, CancellationToken ct = default)
    {
        var roleIds = (await _ctx.UserRoles.AsNoTracking().Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync(ct)).ToHashSet();
        var assignments = await _ctx.RoleAssignments.Where(a => a.UserId == userId).ToListAsync(ct);
        var changes = 0;

        foreach (var a in assignments.Where(a => a.IsActive && IsMirror(a) && !roleIds.Contains(a.RoleId)))
        {
            a.IsActive = false;                     // switched off, not deleted: the history stays
            a.EffectiveTo = Clock.Now;
            a.Reason = MirrorReason;
            changes++;
        }

        foreach (var roleId in roleIds)
        {
            if (assignments.Any(a => a.RoleId == roleId && a.IsActive && IsMirror(a))) continue;
            var dormant = assignments.FirstOrDefault(a => a.RoleId == roleId && !a.IsActive && a.AssignmentType == "Direct" && a.ScopeType == "Global"
                                                          && a.ScopeValue == null && a.Reason == MirrorReason);
            if (dormant != null) { dormant.IsActive = true; dormant.EffectiveTo = null; }
            else _ctx.RoleAssignments.Add(new RoleAssignment { UserId = userId, RoleId = roleId, ScopeType = "Global", AssignmentType = "Direct",
                IsActive = true, Reason = MirrorReason });
            changes++;
        }

        if (changes > 0) await _ctx.SaveChangesAsync(ct);
        return changes;
    }
}
