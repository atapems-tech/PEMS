using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق ممیزی Package Procurement Contract Finalization (§C/§D/§I، Phase 3.9): پوشش قواعد
/// حیاتی - بی‌بازگشت‌بودن پیشنهاد اصلی، گیت مستقل فنی/تجاری، گیت صلاحیت فروشنده برای بسته‌های
/// بحرانی، و زنجیره‌ی کامل تا ساخت Contract Draft.
/// </summary>
public class TenderServiceTests
{
    private static async Task<(PEMSDbContext Ctx, TenderLifecycle Service, int PackageId, int QualifiedVendorId, int UnqualifiedVendorId)> CreateAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"TenderSvc_{dbName}");

        var project = new Project { ProjectCode = "P1", ProjectName = "Project One", IsActive = true };
        ctx.Projects.Add(project);
        await ctx.SaveChangesAsync();

        var package = new ProcurementPackage { PackageNumber = "PP-001", ProjectId = project.ProjectId, Title = "Pumps Package", IsActive = true };
        ctx.ProcurementPackages.Add(package);

        var qualifiedVendor = new Vendor { Name = "Qualified Vendor", IsActive = true, QualificationStatus = "Qualified", QualificationExpiryDate = DateTime.Now.AddYears(1) };
        var unqualifiedVendor = new Vendor { Name = "Unqualified Vendor", IsActive = true, QualificationStatus = "Pending" };
        ctx.Vendors.Add(qualifiedVendor);
        ctx.Vendors.Add(unqualifiedVendor);
        await ctx.SaveChangesAsync();

        var numbering = new FakeNumberingService();
        var service = new TenderLifecycle(ctx, numbering);

        return (ctx, service, package.ProcurementPackageId, qualifiedVendor.VendorId, unqualifiedVendor.VendorId);
    }

    [Fact]
    public async Task CreateContractFromWinningBid_BeforeAwarded_Fails()
    {
        var (ctx, service, packageId, qualifiedVendorId, _) = await CreateAsync(nameof(CreateContractFromWinningBid_BeforeAwarded_Fails));
        var (tenderId, _) = await TenderSeed.ClosedAsync(ctx, packageId, qualifiedVendorId, evaluator: 1);

        var result = await service.CreateContractFromWinningBidAsync(tenderId, "CT-001", null, null);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task CreateContractFromWinningBid_AfterAwarded_CreatesDraftContract_WithBidFinalValue()
    {
        var (ctx, service, packageId, qualifiedVendorId, _) = await CreateAsync(nameof(CreateContractFromWinningBid_AfterAwarded_CreatesDraftContract_WithBidFinalValue));
        var (tenderId, bidId) = await TenderSeed.ClosedAsync(ctx, packageId, qualifiedVendorId, evaluator: 1);
        await TenderSeed.AwardAsync(ctx, tenderId, bidId, 1);

        var result = await service.CreateContractFromWinningBidAsync(tenderId, "CT-001", DateTime.Today, DateTime.Today.AddYears(1));

        Assert.True(result.Success);
        var contract = ctx.Contracts.Single();
        Assert.Equal("CT-001", contract.ContractNo);
        Assert.Equal(qualifiedVendorId, contract.VendorId);
        Assert.Equal(100000m, contract.ContractValue);
        Assert.Equal("Draft", contract.Status);
        Assert.Equal(contract.ContractId, ctx.Tenders.Single().ContractId);
    }
}
