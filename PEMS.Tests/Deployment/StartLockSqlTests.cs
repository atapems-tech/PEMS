using PEMS.Persistence.Initialization;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Deployment;

/// <summary>
/// SCRUM-1359: the start lock against a real SQL Server (<see cref="ThrowawaySqlServer"/>): a second start on the same database waits for the first, stops with a clear message when the
/// first is still starting after the wait, and goes on once the first has finished. The lock is taken in tempdb: it creates nothing and belongs to its session.
/// </summary>
public class StartLockSqlTests
{
    private static string Connection() => ThrowawaySqlServer.DatabaseConnection(ThrowawaySqlServer.ServerConnection(), "tempdb");

    [Fact]
    public async Task A_second_start_waits_for_the_first_and_goes_on_when_it_has_finished()
    {
        var first = await StartLock.AcquireAsync(Connection(), StartLockOptions.Default, null);
        Assert.True(first.Held);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => StartLock.AcquireAsync(Connection(), new StartLockOptions(TimeSpan.FromMilliseconds(200)), null));
        Assert.StartsWith("Start stopped: another instance has been starting on this database", refused.Message, StringComparison.Ordinal);

        var waiting = StartLock.AcquireAsync(Connection(), new StartLockOptions(TimeSpan.FromSeconds(30)), null);
        await first.DisposeAsync();
        await using var second = await waiting;
        Assert.True(second.Held);
        Assert.False(first.Held);
    }
}
