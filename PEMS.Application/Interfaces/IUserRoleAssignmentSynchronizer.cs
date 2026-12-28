namespace PEMS.Application.Interfaces;

/// <summary>هم‌ترازسازی «آینه‌ی» نقش‌های Identity (AspNetUserRoles) با RoleAssignments.</summary>
public interface IUserRoleAssignmentSynchronizer
{
    Task<int> SyncAsync(int userId, CancellationToken ct = default);
}
