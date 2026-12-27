using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

/// <summary>The central authorization decision: Authorize(user, resource, action, resourceId, context).</summary>
public interface IAccessControlService
{
    /// <summary>تصمیم کامل و آگاه از کاربر - نقش‌ها از AspNetUserRoles ∪ RoleAssignment فعال/غیرمنقضی حل می‌شوند، یک ردیف AuthorizationAuditLog ثبت
    /// می‌شود.</summary>
    Task<AccessDecision> AuthorizeAsync(AccessControlRequest request);

    /// <summary>تصمیم فقط بر اساس فهرست نقش (بدون Scope/SoD/انقضا/ثبت Audit) - صرفاً برای سازگاری رفتاری با HasPermissionAsync/HasActionAsync موجود که امروز
    /// فقط لیست نقش در اختیار دارند، نه UserId.</summary>
    Task<AccessDecision> AuthorizeForRolesAsync(IEnumerable<string> roles, string resourceName, string actionName);

    /// <summary>The same decision on many permissions at once, in the order given.</summary>
    async Task<IReadOnlyList<AccessDecision>> AuthorizeForRolesAsync(IReadOnlyCollection<string> roles, IReadOnlyCollection<Permission> permissions)
    {
        var decisions = new List<AccessDecision>();
        foreach (var permission in permissions) decisions.Add(await AuthorizeForRolesAsync(roles, permission.ResourceName, permission.ActionName));
        return decisions;
    }

    /// <summary>ثبت یک تلاش «ردشده» که پیش از رسیدن به AuthorizeAsync متوقف شده (رد فقط-نقش، هویت نامشخص) در همان جدول AuthorizationAuditLog.</summary>
    Task RecordDenialAsync(int? userId, string resourceName, string actionName, string? resourceId, string? ipAddress,
        AccessDecisionReason reason, string detail) => Task.CompletedTask;
}
