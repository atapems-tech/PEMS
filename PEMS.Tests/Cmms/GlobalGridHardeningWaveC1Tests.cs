using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Cmms;

/// <summary>
/// طبق «PEMS — Global Grid Hardening» Wave C1 (P1): این Grid‌ها قبلاً کل جدول (بعضی‌هاشون
/// دو بار - مثل Transmittal که یک Query جدا برای SupersededBy می‌زد) بدون Skip/Take بارگذاری
/// می‌کردند. این تست‌ها GetPagedAsync تازه‌اضافه‌شده را روی هر ۶ سرویس تأیید می‌کنند: صفحه‌بندی
/// واقعی، TotalCount درست، و محاسبات Subquery همبسته (ItemsCount/ActionItemCount/...).
/// </summary>
public class GlobalGridHardeningWaveC1Tests
{
    // Meeting: SCRUM-1100 removed MeetingService; the list pages and counts its action items through the generic entity grid (MeetingDefinitionsTests).

    // ================= Vendor =================

    [Fact]
    public async Task Vendor_GetPagedAsync_PagesCorrectly_AndIncludesInactiveVendors()
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"WaveC1Vendor_{nameof(Vendor_GetPagedAsync_PagesCorrectly_AndIncludesInactiveVendors)}");
        var service = new VendorService(ctx);

        for (var i = 0; i < 24; i++)
        {
            ctx.Vendors.Add(new Vendor
            {
                VendorId = i + 1,
                Name = $"Vendor {i:D2}",
                // نیمی غیرفعال - طبق GetAllAsync موجود، فیلتر IsActive عمداً اعمال نمی‌شود
                IsActive = i % 2 == 0
            });
        }
        await ctx.SaveChangesAsync();

        var page1 = await service.GetPagedAsync(1, 20);
        Assert.Equal(24, page1.TotalCount);
        Assert.Equal(20, page1.Items.Count);
        Assert.Contains(page1.Items, x => !x.IsActive);

        var page2 = await service.GetPagedAsync(2, 20);
        Assert.Equal(4, page2.Items.Count);
    }

    // ================= ProcurementPackage =================

    [Fact]
    public async Task ProcurementPackage_GetPagedAsync_PagesCorrectly_AndFiltersInactive()
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"WaveC1ProcPkg_{nameof(ProcurementPackage_GetPagedAsync_PagesCorrectly_AndFiltersInactive)}");
        var service = new ProcurementPackageLifecycle(ctx);

        ctx.Projects.Add(new Project { ProjectId = 1, ProjectCode = "P1", ProjectName = "Project One", IsActive = true });
        await ctx.SaveChangesAsync();

        for (var i = 0; i < 23; i++)
        {
            ctx.ProcurementPackages.Add(new ProcurementPackage
            {
                ProcurementPackageId = i + 1,
                PackageNumber = $"PP-{i:D3}",
                ProjectId = 1,
                Title = $"Package {i}",
                Stage = "MR",
                Status = "Open",
                IsActive = true,
                CreatedDate = DateTime.Today.AddDays(-i)
            });
        }
        // این یکی نباید در نتیجه بیاید
        ctx.ProcurementPackages.Add(new ProcurementPackage
        {
            ProcurementPackageId = 999,
            PackageNumber = "PP-INACTIVE",
            ProjectId = 1,
            Title = "Inactive",
            Stage = "MR",
            Status = "Open",
            IsActive = false,
            CreatedDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var page1 = await service.GetPagedAsync(1, 20);
        Assert.Equal(23, page1.TotalCount);
        Assert.Equal(20, page1.Items.Count);
        Assert.DoesNotContain(page1.Items, x => x.ProcurementPackageId == 999);

        var page2 = await service.GetPagedAsync(2, 20);
        Assert.Equal(3, page2.Items.Count);
    }
}
