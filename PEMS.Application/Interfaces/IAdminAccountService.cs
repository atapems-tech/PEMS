using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>حساب‌های مدیر: محافظ آخرین مدیر فعال و ریست حساب یک مدیر توسط مدیر دیگر.</summary>
public interface IAdminAccountService
{
    Task<bool> WouldLeaveNoActiveAdminAsync(int userId, bool willBeActive, bool willBeAdmin, CancellationToken ct = default);

    Task<AdminResetResult> ResetAdminAsync(int actorUserId, int targetUserId, string? ipAddress, CancellationToken ct = default);
}
