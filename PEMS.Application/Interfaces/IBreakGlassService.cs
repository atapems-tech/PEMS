using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>بازیابی break-glass روی سرور: وقتی فایل درخواست در پوشه‌ی تعریف‌شده قرار گیرد، صفحه‌ی بازیابی ۱۵ دقیقه باز است.</summary>
public interface IBreakGlassService
{
    BreakGlassWindow GetWindow();

    Task<IReadOnlyList<BreakGlassAdminDto>> GetAdminsAsync(CancellationToken ct = default);

    Task<BreakGlassResetResult> ResetAsync(int targetUserId, string? vendorToken, string? ipAddress, CancellationToken ct = default);

    Task RecordBlockedNetworkAsync(string? ipAddress, CancellationToken ct = default);
}
