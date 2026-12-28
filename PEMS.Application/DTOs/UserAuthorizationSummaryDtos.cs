namespace PEMS.Application.DTOs;

/// <summary>
/// طبق «PEMS — Enterprise User-Centric Authorization Workspace Consolidation»: این DTO عیناً همان
/// شکلی است که قبلاً EffectivePermissionRowVm (خصوصی AuthorizationController) داشت - فقط به لایه‌ی
/// Application منتقل شده تا هم Admin/Authorization و هم Admin/Users بتوانند از همان یک منبع بخوانند،
/// بدون این‌که Persistence به لایه‌ی Web وابسته شود.
/// </summary>
public class EffectivePermissionDto
{
    public string ResourceName { get; set; } = string.Empty;
    public string ActionName { get; set; } = string.Empty;
    public string PermissionName => $"{ResourceName}.{ActionName}";
    public bool Allowed { get; set; }
    public bool IsDestructive { get; set; }
    public string? Detail { get; set; }
}

/// <summary>How far a user is exposed to a segregation-of-duties policy: the user's roles hold both sides of an active policy. It is not a conflict: a
/// violation only shows at a real decision on one record, from the history in AuthorizationAuditLog (AccessControlService.DecideForUserAsync). The page never
/// shows this as "clear" or "violation".</summary>
public class SoDExposureDto
{
    public string PermissionAName { get; set; } = string.Empty;
    public string PermissionBName { get; set; } = string.Empty;
    public string? PolicyDescription { get; set; }
    public bool UserHoldsBoth { get; set; }
}
