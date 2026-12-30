namespace PEMS.Application.Interfaces;

/// <summary>Keeps the role assignments equal to the Identity roles (AspNetUserRoles) they mirror.</summary>
public interface IUserRoleAssignmentSynchronizer
{
    Task<int> SyncAsync(int userId, CancellationToken ct = default);
}
