using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

/// <summary>The tables of access control (Permission, RolePermissionGrant, RoleAssignment, AuthorizationAuditLog), one family in one file.</summary>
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

    // the domain may not know Persistence.Identity, so the foreign key is set here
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

    // optional key to the user who delegated; Restrict, so deleting that user does not wipe old delegations
    builder.HasOne<ApplicationUser>()
        .WithMany()
        .HasForeignKey(x => x.DelegatedByUserId)
        .OnDelete(DeleteBehavior.Restrict);
});

/// <summary>"PermissionA conflicts with PermissionB": two separate keys to Permission, each with the constraint name EF Core gives it.</summary>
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

    // no foreign key to ApplicationUser on purpose, as with AuditLog.UserId: writing the audit must never fail on a reference
});
