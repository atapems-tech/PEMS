using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Procurement;

/// <summary>
/// P0 / شناسه‌ها (بدون Migration): شماره‌ی PO / قرارداد / بسته‌ی تدارکات دستی بودند و هیچ اعتبارسنجی یا یکتایی‌ای نداشتند. تا زمان
/// تصویب ایندکس‌های یکتای دیتابیس، بررسی در لایه‌ی سرویس انجام می‌شود (محافظ رقابت هم‌زمان دقیق نیست - محدودیت مستند).
/// </summary>
public class IdentifierValidationTests
{
    private static PEMSDbContext NewCtx(string name) => PemsDbContextFactory.CreateInMemory($"IdP0_{name}");

    // -------------------------------------------------------------- PO
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PurchaseOrder_BlankNumber_IsRejected(string number)
    {
        var ctx = NewCtx(nameof(PurchaseOrder_BlankNumber_IsRejected) + number.Length);
        var service = new PurchaseOrderService(ctx);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(number, 1, 1, null, null, 10m));
        Assert.Equal(0, await ctx.PurchaseOrders.CountAsync());
    }

    [Fact]
    public async Task PurchaseOrder_DuplicateNumberInTheSameProject_IgnoringCaseAndSpaces_IsRejected()
    {
        var ctx = NewCtx(nameof(PurchaseOrder_DuplicateNumberInTheSameProject_IgnoringCaseAndSpaces_IsRejected));
        var service = new PurchaseOrderService(ctx);
        await service.CreateAsync("PO-100", 1, 1, null, null, 10m);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync("  po-100 ", 1, 2, null, null, 20m));

        Assert.Equal(1, await ctx.PurchaseOrders.CountAsync());
    }

    [Fact]
    public async Task PurchaseOrder_SameNumberInADifferentProject_IsAllowed_AndNegativeValueIsRejected()
    {
        var ctx = NewCtx(nameof(PurchaseOrder_SameNumberInADifferentProject_IsAllowed_AndNegativeValueIsRejected));
        var service = new PurchaseOrderService(ctx);
        await service.CreateAsync("PO-100", 1, 1, null, null, 10m);

        await service.CreateAsync("PO-100", 2, 1, null, null, 10m);                         // پروژه‌ی دیگر: مجاز (همان معنای مسیر Import)
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync("PO-200", 1, 1, null, null, -1m));

        Assert.Equal(2, await ctx.PurchaseOrders.CountAsync());
        Assert.All(ctx.PurchaseOrders, po => Assert.Equal("Draft", po.Status));            // رفتار Draft قبلی دست‌نخورده
    }

    // -------------------------------------------------------------- Procurement package
    [Fact]
    public async Task Package_BlankAndDuplicateNumbers_AreRejected_ValidOneStillCreatesAnOpenPackage()
    {
        var ctx = NewCtx(nameof(Package_BlankAndDuplicateNumbers_AreRejected_ValidOneStillCreatesAnOpenPackage));
        var service = new ProcurementPackageLifecycle(ctx);
        await service.CreateAsync("PP-1", 1, null, "Pumps", null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync("   ", 1, null, "x", null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(" PP-1 ", 1, null, "y", null));

        var package = await ctx.ProcurementPackages.SingleAsync();
        Assert.Equal("Open", package.Status);
        Assert.Equal("MR", package.Stage);
    }
}
