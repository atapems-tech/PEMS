using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق سند RBAC-ABAC Authorization Architecture (فاز ۱ - مدل داده‌ی هسته): پیکربندی چهار
/// Entity جدید (Permission, RolePermissionGrant, RoleAssignment, AuthorizationAuditLog) در یک
/// فایل - هم‌الگو با DocumentCoreConfigurations.cs (یک فایل برای یک خانواده‌ی به‌هم‌مرتبط).
/// </summary>
public sealed class PermissionConfiguration() : Mapping<Permission>(builder =>
{
    builder.HasIndex(x => x.Name).IsUnique();
    builder.Length(200, x => x.Name);
    builder.Length(100, x => x.ResourceName, x => x.ActionName);
    builder.Length(500, x => x.Description);
});

public sealed class RolePermissionGrantConfiguration() : Mapping<RolePermissionGrant>(builder =>
{
    builder.HasIndex(x => new { x.RoleId, x.PermissionId }).IsUnique();

    // طبق الگوی WebAuthnCredential/PermitApprovalAuditRecord: Domain نباید به
    // Persistence.Identity وابسته شود - پیوند FK این‌جا (لایه‌ی Persistence) برقرار می‌شود
    builder.HasOne<ApplicationRole>()
        .WithMany()
        .HasForeignKey(x => x.RoleId)
        .OnDelete(DeleteBehavior.Cascade);

    builder.PartOf(x => x.Permission);
});

public sealed class RoleAssignmentConfiguration() : Mapping<RoleAssignment>(builder =>
{
    builder.HasIndex(x => new { x.UserId, x.RoleId, x.ScopeType, x.ScopeValue });
    builder.Length(50, x => x.ScopeType);
    builder.Length(200, x => x.ScopeValue);
    builder.Length(30, x => x.AssignmentType);
    builder.Length(500, x => x.Reason);

    builder.HasOne<ApplicationUser>()
        .WithMany()
        .HasForeignKey(x => x.UserId)
        .OnDelete(DeleteBehavior.Cascade);

    builder.HasOne<ApplicationRole>()
        .WithMany()
        .HasForeignKey(x => x.RoleId)
        .OnDelete(DeleteBehavior.Restrict);

    // طبق درخواست: FK اختیاری به کاربری که تفویض کرده - Restrict تا حذف تفویض‌کننده
    // زنجیره‌ی تفویض‌های تاریخی را پاک نکند
    builder.HasOne<ApplicationUser>()
        .WithMany()
        .HasForeignKey(x => x.DelegatedByUserId)
        .OnDelete(DeleteBehavior.Restrict);
});

/// <summary>
/// طبق سند RBAC-ABAC Authorization Architecture بخش ۱۰ (فاز ۲): «PermissionA CONFLICTS WITH
/// PermissionB» - دو FK مستقل به Permission (نه یک رابطه‌ی خودارجاع)، هرکدام نام محدودیت
/// جداگانه‌ی خودکار EF Core را می‌گیرند.
/// </summary>
public sealed class SoDPolicyConfiguration() : Mapping<SoDPolicy>(builder =>
{
    builder.Length(500, x => x.Description);

    builder.HasIndex(x => new { x.PermissionAId, x.PermissionBId }).IsUnique();

    builder.Restrict(x => x.PermissionA, x => x.PermissionB);
});

public sealed class AuthorizationAuditLogConfiguration() : Mapping<AuthorizationAuditLog>(builder =>
{
    builder.HasIndex(x => x.Timestamp);
    builder.HasIndex(x => new { x.UserId, x.Timestamp });

    builder.Length(100, x => x.ResourceName, x => x.ActionName, x => x.ResourceId);
    builder.Length(50, x => x.ScopeType);
    builder.Length(200, x => x.ScopeValue);
    builder.Length(30, x => x.Decision);
    builder.Length(500, x => x.Reason);
    builder.Length(64, x => x.IpAddress);

    // عمداً بدون FK به ApplicationUser (نه Domain nav نه Persistence Configuration) -
    // ثبت Audit هرگز نباید به خاطر محدودیت ارجاعی شکست بخورد، دقیقاً هم‌الگو با AuditLog.UserId
});
