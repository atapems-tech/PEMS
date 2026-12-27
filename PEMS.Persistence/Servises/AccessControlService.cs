using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>The central engine of the authorization decisions. AuthorizeForRolesAsync must repeat HasPermissionAsync and HasActionAsync exactly
/// (AccessControlParityTests), as both hand over to it; so DecideAsync (roles only) has no scope and no segregation of duties: those stand only in
/// AuthorizeAsync, which knows the user.
/// Security: the bypass of SystemAdmin does not count for ExecutionGate.EmergencyOverride, on both ways; a break-glass right is never implicit.</summary>
public class AccessControlService : IAccessControlService
{
    private readonly PEMSDbContext _context;
    private readonly TimeProvider _clock;

    public AccessControlService(PEMSDbContext context, TimeProvider? clock = null)
    {
        _context = context;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<AccessDecision> AuthorizeForRolesAsync(IEnumerable<string> roles, string resourceName, string actionName)
    {
        return await DecideAsync(roles.ToList(), resourceName, actionName);
    }

    public async Task<AccessDecision> AuthorizeAsync(AccessControlRequest request)
    {
        var decision = await DecideForUserAsync(request.UserId, request.ResourceName, request.ActionName, request.ResourceId, request.Context);

        _context.AuthorizationAuditLogs.Add(new AuthorizationAuditLog
        {
            UserId = request.UserId,
            ResourceName = request.ResourceName,
            ActionName = request.ActionName,
            ResourceId = request.ResourceId,
            ScopeType = decision.MatchedScopeType,
            ScopeValue = decision.MatchedScopeValue,
            Decision = decision.Reason.ToString(),
            Reason = decision.Detail,
            IpAddress = request.IpAddress,
            Timestamp = _clock.GetLocalNow().LocalDateTime
        });
        await _context.SaveChangesAsync();

        return decision;
    }

    public async Task RecordDenialAsync(int? userId, string resourceName, string actionName, string? resourceId, string? ipAddress,
        AccessDecisionReason reason, string detail)
    {
        if (reason == AccessDecisionReason.Allow)
            throw new ArgumentException("RecordDenialAsync only records denials.", nameof(reason));

        _context.AuthorizationAuditLogs.Add(new AuthorizationAuditLog
        {
            UserId = userId,
            ResourceName = resourceName,
            ActionName = actionName,
            ResourceId = resourceId,
            Decision = reason.ToString(),
            Reason = detail,
            IpAddress = ipAddress,
            Timestamp = _clock.GetLocalNow().LocalDateTime
        });
        await _context.SaveChangesAsync();
    }

    private record RoleGrant(int RoleId, string RoleName, string ScopeType, string? ScopeValue);

    /// <summary>
    /// اقداماتی که «بای‌پس سراسری SystemAdmin» شامل آن‌ها نمی‌شود و حتی SystemAdmin هم باید
    /// RolePermissionGrant صریح (و قابل‌ممیزی) برای آن داشته باشد؛ در مسیر کاربر-آگاه، SoD هم
    /// روی آن اعمال می‌شود. (۱) Break-Glass موجود: ExecutionGate.EmergencyOverride. (۲) تاییدیه‌های مستقل چرخه‌ی تدارکات که SystemAdmin نباید بی‌صدا جای
    /// تاییدکننده‌ی مستقل را بگیرد: ProcurementPackage / Tender / PurchaseOrder / Contracts با
    /// Approve. هیچ Grant برای SystemAdmin Seed نمی‌شود (Fail-Closed)؛ دسترسی اضطراری فقط با
    /// Grant صریح و ثبت‌شده توسط مدیر دارای اختیار ممکن است.
    /// </summary>
    public static bool RequiresExplicitGrant(string resourceName, string actionName)
    {
        if (resourceName == "ExecutionGate" && actionName == "EmergencyOverride") return true;
        return actionName == "Approve" && ExplicitGrantApprovalResources.Contains(resourceName);
    }

    private static readonly HashSet<string> ExplicitGrantApprovalResources = new(StringComparer.Ordinal)
    {
        "ProcurementPackage", "Tender", "PurchaseOrder", "Contracts"
    };

    /// <summary>
    /// طبق سند بخش ۱۱ (Scope-Based Access) + بخش ۱۰ (Separation of Duties) - مسیر کامل و
    /// آگاه از کاربر: نقش (با احترام به Bypass/Break-Glass موجود در DecideAsync)، سپس Scope
    /// دقیقاً روی همان RoleAssignment که مجوز را داده (نه هر نقشی که کاربر دارد)، سپس SoD روی
    /// همان ResourceId از تاریخچه‌ی واقعی AuthorizationAuditLog.
    /// </summary>
    private async Task<AccessDecision> DecideForUserAsync(
        int userId, string resourceName, string actionName, string? resourceId, IDictionary<string, string>? context)
    {
        var grants = await ResolveUserRoleGrantsAsync(userId);

        if (!RequiresExplicitGrant(resourceName, actionName) && grants.Any(g => g.RoleName == SystemRoles.SystemAdmin))
            return ByAdministrator();

        var permission = await _context.Permissions
            .FirstOrDefaultAsync(p => p.ResourceName == resourceName && p.ActionName == actionName && p.IsActive);

        if (permission == null)
            return AccessDecision.Deny(AccessDecisionReason.DeniedByRole,
                T($"مجوزی برای «{resourceName}.{actionName}» تعریف نشده است.", $"No permission is defined for \"{resourceName}.{actionName}\"."));

        if (grants.Count == 0)
            return AccessDecision.Deny(AccessDecisionReason.DeniedByRole, T("کاربر هیچ نقشی ندارد.", "The user has no role."));

        var roleIds = grants.Select(g => g.RoleId).Distinct().ToList();
        var grantedRoleIds = await _context.RolePermissionGrants
            .Where(g => g.IsActive && g.PermissionId == permission.PermissionId && roleIds.Contains(g.RoleId))
            .Select(g => g.RoleId)
            .ToListAsync();

        if (grantedRoleIds.Count == 0)
            return AccessDecision.Deny(AccessDecisionReason.DeniedByRole,
                T($"هیچ‌کدام از نقش‌های کاربر مجوز «{permission.Name}» ندارند.", $"None of the roles of the user has the permission \"{permission.Name}\"."));

        var qualifyingGrants = grants.Where(g => grantedRoleIds.Contains(g.RoleId)).ToList();

        // طبق بخش ۱۱ سند: نقش سراسری (Global - مثلاً از AspNetUserRoles مستقیم) همیشه عبور
        // می‌کند؛ نقش Scope‌دار فقط وقتی که مقدار Scope درخواست با ScopeValue تخصیص یکی باشد
        var scopeMatch = qualifyingGrants.FirstOrDefault(g =>
            g.ScopeType == "Global" ||
            (context != null && context.TryGetValue(g.ScopeType, out var ctxVal)
                && string.Equals(ctxVal, g.ScopeValue, StringComparison.OrdinalIgnoreCase)));

        if (scopeMatch == null)
            return AccessDecision.Deny(AccessDecisionReason.DeniedByScope,
                T($"نقش‌های کاربر مجوز «{permission.Name}» را فقط در محدوده‌ی خاصی دارند که با درخواست فعلی مطابقت ندارد.",
                    $"The roles of the user have the permission \"{permission.Name}\" only in a scope that does not match this request."));

        if (!string.IsNullOrWhiteSpace(resourceId) && await DutyConflictAsync(userId, permission, resourceId) is { } conflict) return conflict;

        return AccessDecision.Allow(scopeMatch.RoleName,
            T($"از طریق نقش «{scopeMatch.RoleName}» (محدوده: {scopeMatch.ScopeType})",
                $"Through the role \"{scopeMatch.RoleName}\" (scope: {scopeMatch.ScopeType})"),
            scopeMatch.ScopeType, scopeMatch.ScopeValue);
    }

    /// <summary>طبق بخش ۱۰ سند (Separation of Duties): آیا همین کاربر قبلاً یک Action متعارض را روی همین دقیقاً رکورد انجام داده؟
    /// فقط وقتی ResourceId مشخص باشد قابل‌بررسی است. The refusal, or null when there is no conflict.</summary>
    private async Task<AccessDecision?> DutyConflictAsync(int userId, Permission permission, string resourceId)
    {
        var conflictingPolicies = await _context.SoDPolicies
            .Include(p => p.PermissionA)
            .Include(p => p.PermissionB)
            .Where(p => p.IsActive &&
                (p.PermissionAId == permission.PermissionId || p.PermissionBId == permission.PermissionId))
            .ToListAsync();

        foreach (var policy in conflictingPolicies)
        {
            var pairedPermission = policy.PermissionAId == permission.PermissionId ? policy.PermissionB : policy.PermissionA;
            if (pairedPermission == null) continue;

            var priorAllow = await _context.AuthorizationAuditLogs.AnyAsync(a =>
                a.UserId == userId &&
                a.ResourceId == resourceId &&
                a.ResourceName == pairedPermission.ResourceName &&
                a.ActionName == pairedPermission.ActionName &&
                a.Decision == nameof(AccessDecisionReason.Allow));

            if (priorAllow)
                return AccessDecision.Deny(AccessDecisionReason.DeniedBySoD,
                    T($"طبق سیاست تفکیک وظایف، کاربری که «{pairedPermission.Name}» را روی این رکورد انجام داده ",
                        $"Under the separation-of-duties policy a user who did \"{pairedPermission.Name}\" on this record ")
                    + T($"نمی‌تواند «{permission.Name}» را هم روی همان رکورد انجام دهد.", $"may not also do \"{permission.Name}\" on it."));
        }

        return null;
    }

    private async Task<List<RoleGrant>> ResolveUserRoleGrantsAsync(int userId)
    {
        var direct = await (
            from userRole in _context.UserRoles
            where userRole.UserId == userId
            join role in _context.Roles on userRole.RoleId equals role.Id
            select new RoleGrant(role.Id, role.Name!, "Global", null)
        ).ToListAsync();

        var now = _clock.GetLocalNow().LocalDateTime;
        var assigned = await (
            from assignment in _context.RoleAssignments
            where assignment.UserId == userId && assignment.IsActive
                && (assignment.EffectiveFrom == null || assignment.EffectiveFrom <= now)
                && (assignment.EffectiveTo == null || assignment.EffectiveTo >= now)
            join role in _context.Roles on assignment.RoleId equals role.Id
            select new RoleGrant(role.Id, role.Name!, assignment.ScopeType, assignment.ScopeValue)
        ).ToListAsync();

        return direct.Concat(assigned).ToList();
    }

    private async Task<AccessDecision> DecideAsync(List<string> roleNames, string resourceName, string actionName)
    {
        // طبق بند ۱۲ سند PEMS-SEC-PERMIT-AUTH-001: یک نقش SystemAdmin عادی نباید به‌طور خودکار
        // اختیار Break-Glass داشته باشد - حتی SystemAdmin باید یک RolePermissionGrant صریح داشته باشد
        if (Bypasses(roleNames, resourceName, actionName)) return ByAdministrator();
        var permission = await _context.Permissions.FirstOrDefaultAsync(p => p.ResourceName == resourceName && p.ActionName == actionName && p.IsActive);
        return permission is null ? Undefined(resourceName, actionName) : (await AuthorizeForRolesAsync(roleNames, [permission]))[0];
    }

    /// <summary>SCRUM-1429: the decision on many permissions at once, in the order given, with two reads for all of them.</summary>
    public async Task<IReadOnlyList<AccessDecision>> AuthorizeForRolesAsync(IReadOnlyCollection<string> roles, IReadOnlyCollection<Permission> permissions)
    {
        var known = await _context.Roles.Where(r => r.Name != null && roles.Contains(r.Name)).Select(r => new { r.Id, Name = r.Name! }).ToListAsync();
        var ids = known.Select(r => r.Id).ToList();
        var only = permissions.Count == 1 ? permissions.First().PermissionId : (int?)null;
        var grants = ids.Count == 0 ? [] : await _context.RolePermissionGrants.Where(g => g.IsActive && ids.Contains(g.RoleId)
            && (only == null || g.PermissionId == only))
            .Select(g => new { g.PermissionId, g.RoleId }).ToListAsync();
        var holders = grants.ToLookup(g => g.PermissionId, g => g.RoleId);
        return permissions.Select(Decide).ToList();

        AccessDecision Decide(Permission permission)
        {
            if (Bypasses(roles, permission.ResourceName, permission.ActionName)) return ByAdministrator();
            if (!permission.IsActive) return Undefined(permission.ResourceName, permission.ActionName);
            if (roles.Count == 0) return AccessDecision.Deny(AccessDecisionReason.DeniedByRole, T("کاربر هیچ نقشی ندارد.", "The user has no role."));
            if (known.Count == 0)
                return AccessDecision.Deny(AccessDecisionReason.DeniedByRole,
                T("هیچ‌کدام از نقش‌های کاربر شناخته‌شده نیست.", "None of the roles of the user is known."));
            if (!holders.Contains(permission.PermissionId))
                return AccessDecision.Deny(AccessDecisionReason.DeniedByRole,
                T($"هیچ‌کدام از نقش‌های کاربر مجوز «{permission.Name}» ندارند.", $"None of the roles of the user has the permission \"{permission.Name}\"."));
            var role = known.First(r => r.Id == holders[permission.PermissionId].Min()).Name;
            return AccessDecision.Allow(role, T($"از طریق نقش «{role}»", $"Through the role \"{role}\""));
        }
    }

    private static bool Bypasses(IReadOnlyCollection<string> roles, string resourceName, string actionName)
        => !RequiresExplicitGrant(resourceName, actionName) && roles.Contains(SystemRoles.SystemAdmin);

    private static AccessDecision ByAdministrator()
        => AccessDecision.Allow(SystemRoles.SystemAdmin, T("دسترسی کامل مدیر سیستم", "SystemAdmin bypass"));

    private static AccessDecision Undefined(string resourceName, string actionName)
        => AccessDecision.Deny(AccessDecisionReason.DeniedByRole,
            T($"مجوزی برای «{resourceName}.{actionName}» تعریف نشده است.", $"No permission is defined for \"{resourceName}.{actionName}\"."));
}
