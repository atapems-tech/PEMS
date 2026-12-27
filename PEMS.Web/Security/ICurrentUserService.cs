namespace PEMS.Web.Security;

/// <summary>
/// دسترسی ساده به اطلاعات کاربر جاری (بدون نیاز به تزریق HttpContext در همه‌جا).
/// </summary>
public interface ICurrentUserService
{
    int? UserId { get; }

    /// <summary>The employee of the user's account, read once per request; null without one.</summary>
    int? EmployeeId { get; }

    string? UserName { get; }

    string? FullName { get; }

    bool IsAuthenticated { get; }

    IReadOnlyList<string> Roles { get; }
}
