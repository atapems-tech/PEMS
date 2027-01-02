using PEMS.Persistence.Initialization;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-1582: one installation has one database, and another one that works with it is told.</summary>
public sealed class RunningServersSqlTests
{
    [Fact]
    public async Task Another_installation_that_gave_a_sign_lately_is_named_and_the_own_one_is_not()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        var servers = new RunningServers(sql.ConnectionString, "ONE/PEMS");
        Assert.Empty(await servers.OthersAsync(default));   // a database before its first start

        await sql.ScalarIntAsync("EXEC('CREATE SCHEMA HangFire'); SELECT 1");
        await sql.ScalarIntAsync("""
            CREATE TABLE HangFire.Server (Id nvarchar(200) NOT NULL, LastHeartbeat datetime NOT NULL);
            INSERT HangFire.Server VALUES ('one/pems:17:a', GETUTCDATE()), ('one/test:18:b', GETUTCDATE()), ('one/test:18:c', GETUTCDATE()),
                ('one/a:b:20:e', GETUTCDATE()), ('two/pems:19:d', DATEADD(minute, -10, GETUTCDATE()));
            SELECT COUNT(*) FROM HangFire.Server
            """);
        Assert.Equal(["one/a:b", "one/test"], await servers.OthersAsync(default));
    }
}
