using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>The one-time recovery codes of an administrator.</summary>
public interface IAdminRecoveryCodeService
{
    Task<RecoveryCodeSetResult> GenerateAsync(int userId, CancellationToken ct = default);

    Task<int> GetRemainingCountAsync(int userId, CancellationToken ct = default);

    Task<RecoveryCodeRedeemResult> RedeemAsync(RecoveryCodeRedeemRequest request, CancellationToken ct = default);
}
