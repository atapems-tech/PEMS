using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>کدهای بازیابی یکبارمصرف حساب مدیر.</summary>
public interface IAdminRecoveryCodeService
{
    Task<RecoveryCodeSetResult> GenerateAsync(int userId, CancellationToken ct = default);

    Task<int> GetRemainingCountAsync(int userId, CancellationToken ct = default);

    Task<RecoveryCodeRedeemResult> RedeemAsync(RecoveryCodeRedeemRequest request, CancellationToken ct = default);
}
