using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1154: the ids of the signed-in user, read by the user name: the ApplicationUser and the Employee linked to it; both null for no user or an unknown one.</summary>
public sealed record EntityUser(int? UserId, int? EmployeeId)
{
    public static async Task<EntityUser> OfAsync(PEMSDbContext db, string? userName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userName)) return new(null, null);
        var user = await db.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        return new(user?.Id, user?.EmployeeId);
    }
}
