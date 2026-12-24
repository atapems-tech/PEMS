using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Engineering;

/// <summary>
/// طبق Phase E-01 (رفع P0 ممیزی شماره‌گذاری): این تست‌ها به یک SQL Server واقعی نیاز دارند چون
/// NumberingService.IncrementAsync از T-SQL خام "UPDATE ... OUTPUT" استفاده می‌کند - نه InMemory
/// و نه SQLite این را پشتیبانی می‌کنند. اگر دیتابیس در دسترس نباشد، تست با پیام واضح Fail
/// می‌شود (نه Skip خاموش) - دلیل در PemsDbContextFactory.CreateSqlServerOrThrow مستند است.
/// هر تست از یک ScopeKey تصادفی (GUID) استفاده می‌کند تا با داده‌ی واقعی/سایر اجراهای تست
/// تداخل نکند و نیازی به Cleanup نداشته باشد.
/// </summary>
public class NumberingServiceTests
{
    private static string FreshScope() => $"test-{Guid.NewGuid():N}";

    [Fact]
    public async Task GetNextValueAsync_FirstCall_ReturnsSequenceOne()
    {
        await using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
        var service = new NumberingService(ctx);

        var number = await service.GetNextValueAsync("TestCounter", FreshScope());

        Assert.Equal(1, number);
    }

    [Fact]
    public async Task GetNextValueAsync_SequentialCalls_IncrementWithoutGaps()
    {
        await using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
        var service = new NumberingService(ctx);
        var scope = FreshScope();

        var first = await service.GetNextValueAsync("TestCounter", scope);
        var second = await service.GetNextValueAsync("TestCounter", scope);
        var third = await service.GetNextValueAsync("TestCounter", scope);

        Assert.Equal([1, 2, 3], new[] { first, second, third });
    }

    [Fact]
    public async Task GetNextValueAsync_ConcurrentCalls_NeverProduceDuplicates()
    {
        // طبق درخواست ممیزی: این دقیقاً همان سناریوی باگ اصلی است - دو (اینجا ۱۰) کاربر هم‌زمان
        // برای همون Project+Discipline+DocumentType شماره می‌گیرند.
        var scope = FreshScope();
        const int concurrentRequests = 10;

        // هر Task باید DbContext/NumberingService مستقل خودش را داشته باشد - DbContext Thread-Safe
        // نیست و نباید بین Task های موازی به اشتراک گذاشته شود.
        var tasks = Enumerable.Range(0, concurrentRequests).Select(async _ =>
        {
            await using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
            var service = new NumberingService(ctx);
            return await service.GetNextValueAsync("TestCounter", scope);
        });

        var results = await Task.WhenAll(tasks);

        Assert.Equal(concurrentRequests, results.Distinct().Count());
    }
}
