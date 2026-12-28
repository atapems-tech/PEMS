using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Seed;

/// <summary>Gives every role of a user (AspNetUserRoles) its global role assignment, where it has none.</summary>
public static class AccessControlSeeder
{
    public static async Task SeedRoleAssignmentsAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var userRoles = await db.UserRoles.Select(ur => new { ur.UserId, ur.RoleId }).ToListAsync();
        var assigned = (await db.RoleAssignments.Where(a => a.ScopeType == "Global").Select(a => new { a.UserId, a.RoleId }).ToListAsync()).ToHashSet();
        // the defaults of the class: Global, Direct and active
        db.RoleAssignments.AddRange(userRoles.Where(ur => !assigned.Contains(ur)).Select(ur => new RoleAssignment { UserId = ur.UserId, RoleId = ur.RoleId }));
        await db.SaveChangesAsync();
    }
}
