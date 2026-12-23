using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Procurement;

/// <summary>
/// P0 / F-02 + F-03 (لایه‌ی سرویس): (۱) صلاحیت برنده نباید ردِ ارزیابی اجباری را با «Any(Passed)» نادیده بگیرد؛ (۲) ساخت قرارداد از
/// برنده اتمیک است (قرارداد یتیم/تکراری نمی‌سازد) و شماره‌ی قرارداد را اعتبارسنجی می‌کند.
/// </summary>
public class TenderAwardHardeningTests
{
    private sealed class FailOnNthSave : SaveChangesInterceptor
    {
        public int Calls;
        public int FailOn;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (FailOn > 0 && Calls == FailOn) throw new DbUpdateException("injected failure");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private static PEMSDbContext NewContext(string db, FailOnNthSave? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<PEMSDbContext>()
            .UseInMemoryDatabase(db)
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        if (interceptor != null) builder.AddInterceptors(interceptor);
        return new PEMSDbContext(builder.Options);
    }

    private sealed record Arrange(PEMSDbContext Ctx, TenderLifecycle Service, int TenderId, int BidId);

    /// <summary>An awarded tender: bidding closed, one bid with both evaluations passed, chosen as the winner (the rows are seeded; the award itself is the action tender-select-winner).</summary>
    private static async Task<Arrange> AwardedAsync(string db, FailOnNthSave? interceptor = null)
    {
        var ctx = NewContext(db, interceptor);
        var project = new Project { ProjectCode = "P1", ProjectName = "Project One", IsActive = true };
        ctx.Projects.Add(project);
        await ctx.SaveChangesAsync();
        var package = new ProcurementPackage { PackageNumber = "PP-001", ProjectId = project.ProjectId, Title = "Pumps", IsActive = true };
        var vendor = new Vendor { Name = "Qualified Vendor", IsActive = true, QualificationStatus = "Qualified", QualificationExpiryDate = DateTime.Now.AddYears(1) };
        ctx.ProcurementPackages.Add(package);
        ctx.Vendors.Add(vendor);
        await ctx.SaveChangesAsync();

        var service = new TenderLifecycle(ctx, new FakeNumberingService());
        var (tenderId, bidId) = await TenderSeed.ClosedAsync(ctx, package.ProcurementPackageId, vendor.VendorId, evaluator: 1);
        await TenderSeed.AwardAsync(ctx, tenderId, bidId, 1);
        return new Arrange(ctx, service, tenderId, bidId);
    }

    // ----------------------------------------------------------- F-03 : ساخت قرارداد از برنده
    [Fact]
    public async Task CreateContract_RetryAfterSuccess_IsRejected_AndNeverDuplicatesTheContract()
    {
        var a = await AwardedAsync(nameof(CreateContract_RetryAfterSuccess_IsRejected_AndNeverDuplicatesTheContract));

        var first = await a.Service.CreateContractFromWinningBidAsync(a.TenderId, "CT-100", null, null);
        var retry = await a.Service.CreateContractFromWinningBidAsync(a.TenderId, "CT-101", null, null);

        Assert.True(first.Success);
        Assert.False(retry.Success);
        Assert.Equal(1, await a.Ctx.Contracts.CountAsync());
        Assert.Equal(first.ContractId, (await a.Ctx.Tenders.SingleAsync()).ContractId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateContract_WithBlankNumber_IsRejected(string number)
    {
        var a = await AwardedAsync(nameof(CreateContract_WithBlankNumber_IsRejected) + number.Length);

        var result = await a.Service.CreateContractFromWinningBidAsync(a.TenderId, number, null, null);

        Assert.False(result.Success);
        Assert.Equal(0, await a.Ctx.Contracts.CountAsync());
    }

    [Fact]
    public async Task CreateContract_WithAnExistingNumber_IsRejected()
    {
        var a = await AwardedAsync(nameof(CreateContract_WithAnExistingNumber_IsRejected));
        a.Ctx.Contracts.Add(new Contract { ContractNo = "CT-777", ProjectId = 1, VendorId = 1, Status = "Draft" });
        await a.Ctx.SaveChangesAsync();

        var result = await a.Service.CreateContractFromWinningBidAsync(a.TenderId, " CT-777 ", null, null);

        Assert.False(result.Success);
        Assert.Equal(1, await a.Ctx.Contracts.CountAsync());
        Assert.Null((await a.Ctx.Tenders.SingleAsync()).ContractId);
    }

    /// <summary>
    /// اتمیک‌بودن: هر ذخیره‌ای که شکست بخورد (اولین یا دومین SaveChanges)، نتیجه یا «هیچ‌کدام» یا «قرارداد + اتصال همراه هم» است؛
    /// هرگز قرارداد یتیم بدون اتصال به مناقصه (که پیاده‌سازی قدیمیِ دو-ذخیره‌ای در شکست ذخیره‌ی دوم می‌ساخت).
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CreateContract_WhenASaveFails_NeverLeavesAnOrphanContract(int failingSave)
    {
        var db = nameof(CreateContract_WhenASaveFails_NeverLeavesAnOrphanContract) + failingSave;
        var interceptor = new FailOnNthSave();
        var a = await AwardedAsync(db, interceptor);

        interceptor.Calls = 0;
        interceptor.FailOn = failingSave;
        var result = await a.Service.CreateContractFromWinningBidAsync(a.TenderId, "CT-ORPHAN", null, null);
        interceptor.FailOn = 0;

        // وضعیت پایدار را با Context تازه (بدون Interceptor و بدون Change Tracker قبلی) می‌خوانیم
        using var fresh = NewContext(db);
        var contracts = await fresh.Contracts.CountAsync();
        var tender = await fresh.Tenders.SingleAsync();
        Assert.Equal(tender.ContractId.HasValue ? 1 : 0, contracts);
        if (failingSave == 1) Assert.False(result.Success);
    }
}
