using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>Break-glass recovery on the server: a request file in the configured folder opens the recovery page for 15 minutes.</summary>
public interface IBreakGlassService
{
    BreakGlassWindow GetWindow();

    Task<IReadOnlyList<BreakGlassAdminDto>> GetAdminsAsync(CancellationToken ct = default);

    Task<BreakGlassResetResult> ResetAsync(int targetUserId, string? vendorToken, string? ipAddress, CancellationToken ct = default);

    Task RecordBlockedNetworkAsync(string? ipAddress, CancellationToken ct = default);
}
