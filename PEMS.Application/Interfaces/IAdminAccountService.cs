using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>Administrator accounts: keeps the last active one, and resets one administrator by another.</summary>
public interface IAdminAccountService
{
    Task<bool> WouldLeaveNoActiveAdminAsync(int userId, bool willBeActive, bool willBeAdmin, CancellationToken ct = default);

    Task<AdminResetResult> ResetAdminAsync(int actorUserId, int targetUserId, string? ipAddress, CancellationToken ct = default);
}
