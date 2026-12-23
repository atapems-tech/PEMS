using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS Phase 3 — Equipment Classification Completion» بند ۲۸: هیچ ماژول مجوز جدیدی ساخته نشد - از همان "MaintenanceMasterData" موجود
/// استفاده می‌شود (View برای Dashboard/Queue/Coverage، Edit برای Accept/Reject). SCRUM-691: کنترلر حذف شد؛ خواندن‌ها عملیات تعریف‌محور هستند
/// (PEMS.Web.Functions.Reliability.RegisterPagesFunctions) و گیت، مجوز عملیات است؛ action host پیش از صدا زدن عملیات آن را می‌سنجد.
/// </summary>
public class EquipmentClassificationAuthorizationTests
{
    private static string PermissionOf(string method)
        => ((PEMS.Application.Common.PemsOperationAttribute)typeof(PEMS.Web.Functions.Reliability.RegisterPagesFunctions).GetMethod(method)!
            .GetCustomAttributes(typeof(PEMS.Application.Common.PemsOperationAttribute), false)[0]).Permission!;

    private static async Task<bool> MayAsync(string dbName, string? role, string method)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"EquipClassAuth_{dbName}");
        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();
        var permissionService = new PermissionService(ctx, new AccessControlService(ctx));
        await permissionService.SeedDefaultsAsync();
        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());
        var parts = PermissionOf(method).Split('.');
        return await permissionService.HasPermissionAsync(role != null ? new List<string> { role } : new List<string>(), parts[0], parts[1]);
    }

    private class FakeCoverageService : IEquipmentClassCoverageService
    {
        public Task<MaintenanceIntelligenceCoverageSummaryDto> GetCoverageMatrixAsync() => Task.FromResult(new MaintenanceIntelligenceCoverageSummaryDto());
    }

    private static PEMS.Web.Functions.Reliability.RegisterPagesFunctions Ops(string dbName)
        => new(PemsDbContextFactory.CreateInMemory($"EquipClassOps_{dbName}"), new FakeCoverageService());

    [Fact]
    public async Task Coverage_NoPermission_IsNotAllowed()
        => Assert.False(await MayAsync(nameof(Coverage_NoPermission_IsNotAllowed), SystemRoles.QAManager, "CoverageSummaryAsync"));

    [Fact]
    public async Task Coverage_RoleWithView_IsAllowed()
    {
        Assert.True(await MayAsync(nameof(Coverage_RoleWithView_IsAllowed), SystemRoles.Viewer, "CoverageSummaryAsync"));
        Assert.Single(await Ops("coverage").CoverageSummaryAsync());
    }
}
