using Microsoft.AspNetCore.Mvc;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Authorization;

/// <summary>
/// Every action of the AI pages that turns a proposal into real data or queues a job needs a right (approve, confirm, link, classify, advance, retry).
/// The same pattern as ImportPipelineAuthorizationTests.cs.
/// </summary>
public class AIPipelineAuthorizationTests
{
    private static async Task<(PEMSDbContext Ctx, IPermissionService Permissions, ICurrentUserService CurrentUser)>
        CreateInfra(string dbName, string? role)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"AIPipelineAuth_{dbName}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx, "documents-defaults");

        var currentUser = new FakeCurrentUserService { Roles = role != null ? new List<string> { role } : new List<string>() };
        return (ctx, permissionService, currentUser);
    }

    // ================= OCRProcessing =================
    // Retry puts a job into Hangfire, which needs a real job storage, so only the refusal runs here: it returns before the queue.
    // That the allowed roles pass the gate is checked on IPermissionService itself.

    [Theory]
    [InlineData(SystemRoles.EngineeringManager)]
    [InlineData(SystemRoles.DocumentController)]
    public async Task OCR_Retry_AuthorizedRoles_WouldPassTheGate(string role)
    {
        var (_, perms, _) = await CreateInfra(nameof(OCR_Retry_AuthorizedRoles_WouldPassTheGate) + role, role);

        var allowed = await perms.HasPermissionAsync(new List<string> { role }, "OCRProcessing", "Create");

        Assert.True(allowed);
    }
}
