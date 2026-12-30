using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;

namespace PEMS.Tests.Authorization;

/// <summary>
/// A purchase order made by hand is a draft and is issued only by IssueAsync (the right Approve and separation of duties). The general bypass of
/// SystemAdmin does not cover the sensitive approvals of procurement; it stays for other actions, and an explicit emergency grant works.
/// </summary>
public class ProcurementApprovalBreakGlassTests
{
    private static async Task<PEMSDbContext> CreateSeededDbAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"ProcBreakGlass_{dbName}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);
        await ShippedPermissionSets.ApplyAsync(ctx, ShippedPermissionSets.AccessControlPolicies);   // SCRUM-1150: was AccessControlSeeder phase 5

        ctx.Projects.Add(new Project { ProjectId = 1, ProjectCode = "P1", ProjectName = "Project One", IsActive = true });
        ctx.Set<Vendor>().Add(new Vendor { VendorId = 1, Name = "Vendor A", IsActive = true });
        await ctx.SaveChangesAsync();
        return ctx;
    }

    private static async Task<ApplicationUser> AddUserAsync(PEMSDbContext ctx, string userName, string role)
    {
        var user = new ApplicationUser { UserName = userName, Email = $"{userName}@pems.local", FullName = userName };
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();
        var roleEntity = ctx.Roles.First(r => r.Name == role);
        ctx.UserRoles.Add(new IdentityUserRole<int> { UserId = user.Id, RoleId = roleEntity.Id });
        await ctx.SaveChangesAsync();
        return user;
    }

    /// <summary>An explicit grant for a role; makes the permission when it is missing.</summary>
    private static async Task GrantAsync(PEMSDbContext ctx, string role, string resource, string action)
    {
        var permission = await ctx.Permissions.FirstOrDefaultAsync(p => p.ResourceName == resource && p.ActionName == action);
        if (permission == null)
        {
            permission = new Permission { Name = $"{resource}.{action}", ResourceName = resource, ActionName = action, IsActive = true };
            ctx.Permissions.Add(permission);
            await ctx.SaveChangesAsync();
        }
        var roleEntity = ctx.Roles.First(r => r.Name == role);
        ctx.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = roleEntity.Id, PermissionId = permission.PermissionId, IsActive = true });
        await ctx.SaveChangesAsync();
    }

    // ───────────────────── Policy table ─────────────────────

    [Theory]
    [InlineData("ProcurementPackage", "Approve", true)]
    [InlineData("Tender", "Approve", true)]
    [InlineData("PurchaseOrder", "Approve", true)]
    [InlineData("Contracts", "Approve", true)]
    [InlineData("ExecutionGate", "EmergencyOverride", true)]    // the emergency right stays
    [InlineData("ProcurementPackage", "Edit", false)]
    [InlineData("PurchaseOrder", "Create", false)]
    [InlineData("Tender", "Edit", false)]
    [InlineData("Equipment", "Approve", false)]                  // the general bypass of other modules is unchanged
    public void RequiresExplicitGrant_CoversExactlyTheVerifiedSensitiveApprovals(string resource, string action, bool expected)
        => Assert.Equal(expected, AccessRule.RequiresExplicitGrant(resource, action));

    // ───────────────────── SystemAdmin bypass scope (role-only path) ─────────────────────

    [Theory]
    [InlineData("ProcurementPackage")]
    [InlineData("Tender")]
    [InlineData("PurchaseOrder")]
    [InlineData("Contracts")]
    public async Task SystemAdmin_WithoutExplicitGrant_CannotApprove_SensitiveProcurementResources(string resource)
    {
        var ctx = await CreateSeededDbAsync(nameof(SystemAdmin_WithoutExplicitGrant_CannotApprove_SensitiveProcurementResources) + resource);
        var permissions = new PermissionService(ctx, new AccessControlService(ctx));

        var allowed = await permissions.HasPermissionAsync(new List<string> { SystemRoles.SystemAdmin }, resource, "Approve");

        Assert.False(allowed);
    }

    [Theory]
    [InlineData("ProcurementPackage", "Edit")]
    [InlineData("PurchaseOrder", "Create")]
    [InlineData("Tender", "Edit")]
    [InlineData("Contracts", "Edit")]
    public async Task SystemAdmin_StillBypasses_NonApprovalActions(string resource, string action)
    {
        var ctx = await CreateSeededDbAsync(nameof(SystemAdmin_StillBypasses_NonApprovalActions) + resource + action);
        var permissions = new PermissionService(ctx, new AccessControlService(ctx));

        Assert.True(await permissions.HasPermissionAsync(new List<string> { SystemRoles.SystemAdmin }, resource, action));
    }

    [Fact]
    public async Task SystemAdmin_WithExplicitGrant_CanApprove_DocumentedEmergencyAccess()
    {
        var ctx = await CreateSeededDbAsync(nameof(SystemAdmin_WithExplicitGrant_CanApprove_DocumentedEmergencyAccess));
        await GrantAsync(ctx, SystemRoles.SystemAdmin, "ProcurementPackage", "Approve");
        var permissions = new PermissionService(ctx, new AccessControlService(ctx));

        Assert.True(await permissions.HasPermissionAsync(new List<string> { SystemRoles.SystemAdmin }, "ProcurementPackage", "Approve"));
        // an explicit grant for one resource does not open another
        Assert.False(await permissions.HasPermissionAsync(new List<string> { SystemRoles.SystemAdmin }, "Tender", "Approve"));
    }

    [Fact]
    public async Task OrdinaryRole_WithoutApprove_IsDenied_AndAuthorizedApprover_IsAllowed()
    {
        var ctx = await CreateSeededDbAsync(nameof(OrdinaryRole_WithoutApprove_IsDenied_AndAuthorizedApprover_IsAllowed));
        var permissions = new PermissionService(ctx, new AccessControlService(ctx));

        Assert.False(await permissions.HasPermissionAsync(new List<string> { SystemRoles.DisciplineEngineer }, "ProcurementPackage", "Approve"));
        Assert.True(await permissions.HasPermissionAsync(new List<string> { SystemRoles.EngineeringManager }, "ProcurementPackage", "Approve"));
        Assert.True(await permissions.HasPermissionAsync(new List<string> { SystemRoles.ContractManager }, "Tender", "Approve"));
    }

    // ───────────────────── SystemAdmin bypass scope (user-aware path + SoD + audit) ─────────────────────

    [Fact]
    public async Task SystemAdmin_UserAware_WithoutGrant_IsDenied_AndTheDenialIsAudited()
    {
        var ctx = await CreateSeededDbAsync(nameof(SystemAdmin_UserAware_WithoutGrant_IsDenied_AndTheDenialIsAudited));
        var admin = await AddUserAsync(ctx, "admin", SystemRoles.SystemAdmin);

        var decision = await new AccessControlService(ctx).AuthorizeAsync(new AccessControlRequest
        {
            UserId = admin.Id, ResourceName = "ProcurementPackage", ActionName = "Approve", ResourceId = "1"
        });

        Assert.False(decision.Allowed);
        Assert.Equal(AccessDecisionReason.DeniedByRole, decision.Reason);
        Assert.Contains(ctx.AuthorizationAuditLogs, a => a.UserId == admin.Id && a.ActionName == "Approve" && a.Decision != nameof(AccessDecisionReason.Allow));
    }

    [Fact]
    public async Task SystemAdmin_WithExplicitGrant_IsStillSubjectToSoD_OnTheSameRecord()
    {
        var ctx = await CreateSeededDbAsync(nameof(SystemAdmin_WithExplicitGrant_IsStillSubjectToSoD_OnTheSameRecord));
        await GrantAsync(ctx, SystemRoles.SystemAdmin, "ProcurementPackage", "Approve");
        var admin = await AddUserAsync(ctx, "admin", SystemRoles.SystemAdmin);
        var access = new AccessControlService(ctx);

        // the administrator makes the record by the bypass and then tries to approve it
        var create = await access.AuthorizeAsync(new AccessControlRequest
        { UserId = admin.Id, ResourceName = "ProcurementPackage", ActionName = "Create", ResourceId = "7" });
        Assert.True(create.Allowed);

        var approveSame = await access.AuthorizeAsync(new AccessControlRequest
        { UserId = admin.Id, ResourceName = "ProcurementPackage", ActionName = "Approve", ResourceId = "7" });
        var approveOther = await access.AuthorizeAsync(new AccessControlRequest
        { UserId = admin.Id, ResourceName = "ProcurementPackage", ActionName = "Approve", ResourceId = "8" });

        Assert.False(approveSame.Allowed);
        Assert.Equal(AccessDecisionReason.DeniedBySoD, approveSame.Reason);
        Assert.True(approveOther.Allowed);
    }

    // The purchase order itself (Draft on create, issue only when approved) is the model supply.purchase-order and its flow: PurchaseOrderShippedTests.

    [Fact]
    public async Task Entity_DefaultStatus_StaysIssued_ForLegacyAndImportCallers()
        => Assert.Equal("Issued", new PurchaseOrder().Status);
}
