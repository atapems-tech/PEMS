using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public interface INavigationVisibilityOverrideService
{
    /// <summary>همه‌ی استثناهای فعال برای مجموعه‌ای از نام نقش - برای محاسبه‌ی سایدبار یک کاربر واقعی که فقط IReadOnlyList&lt;string&gt; Roles (از
    /// ICurrentUserService) در اختیار دارد، نه RoleId.</summary>
    Task<List<NavigationVisibilityOverrideDto>> GetOverridesForRoleNamesAsync(IEnumerable<string> roleNames);

    Task SetOverrideAsync(int roleId, string moduleKey, string? itemKey, bool isVisible, string? reason, string actingUser);

    Task ClearOverrideAsync(int roleId, string moduleKey, string? itemKey);
}
