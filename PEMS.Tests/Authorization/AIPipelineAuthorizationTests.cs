using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS — P0 AI Pipeline Endpoint Hardening»: AIExtractionController/TableExtractionController/
/// RelationshipController/EngineeringDocumentIntelligenceController/OCRProcessingController هیچ‌کدام
/// بررسی مجوزی نداشتند - Approve/ConfirmRow/BulkConfirm/ConfirmSuggestedLink/ApproveClassification/
/// AdvanceStage/Retry (که پیشنهاد AI را به داده‌ی معتبر تبدیل می‌کنند یا Job پس‌زمینه صف می‌کنند)
/// برای هر کاربر احرازهویت‌شده‌ای باز بودند. همون الگوی ImportPipelineAuthorizationTests.cs.
/// </summary>
public class AIPipelineAuthorizationTests
{
    private static async Task<(PEMSDbContext Ctx, IPermissionService Permissions, ICurrentUserService CurrentUser)>
        CreateInfra(string dbName, string? role)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"AIPipelineAuth_{dbName}");
        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);
        await permissionService.SeedDefaultsAsync();
        await PEMS.Tests.TestSupport.ShippedPermissionSets.ApplyAsync(ctx, "documents-defaults");   // SCRUM-1250: the seeds of these modules moved to the module matrix

        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());

        var currentUser = new FakeCurrentUserService { Roles = role != null ? new List<string> { role } : new List<string>() };
        return (ctx, permissionService, currentUser);
    }

    // ================= OCRProcessing =================
    // طبق ممیزی: OCRProcessingController.Retry مستقیم Hangfire.BackgroundJob.Enqueue (استاتیک، به
    // JobStorage.Current وابسته) را صدا می‌زند - در تست واحد بدون Storage واقعی قابل‌فراخوانی
    // نیست. مسیر «رد بدون مجوز» کاملاً امن تست می‌شود (Forbid قبل از رسیدن به Enqueue برمی‌گردد،
    // پس هیچ Job ای صف نمی‌شود). مسیر «مجاز» بدون واداشتن Hangfire به اجرا، مستقیماً از طریق خودِ
    // IPermissionService تایید می‌شود - اثبات می‌کند نقش‌های مجاز واقعاً از گیت رد می‌شوند.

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
