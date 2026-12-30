using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Engineering;

/// <summary>
/// Needs a real SQL Server, because IncrementAsync uses "UPDATE ... OUTPUT"; without one the tests fail with a clear message (see
/// PemsDbContextFactory.CreateSqlServerOrThrow). Each test takes a random ScopeKey, so it meets no other data and needs no clean-up.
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
        // 10 users ask for a number of the same project, discipline and document type at once
        var scope = FreshScope();
        const int concurrentRequests = 10;

        // each task has its own DbContext, which is not thread-safe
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
