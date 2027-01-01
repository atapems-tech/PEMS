using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Common;
using PEMS.Tests.TestSupport;
using PEMS.Web.Api;

namespace PEMS.Tests.Api;

/// <summary>Heavy: the idempotency keys in a throwaway SQL Server database. Every step has a context of its own, as another server or a later start has.</summary>
public sealed class IdempotentRequestsSqlTests
{
    [Fact]
    public async Task A_key_is_taken_once_kept_for_its_hours_and_removed_after_them()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        async Task<T> OnAsync<T>(Func<IdempotentRequests, Task<T>> run)
        {
            await using var db = sql.NewContext();
            return await run(new IdempotentRequests(db, new IdempotencySettings(24)));
        }
        Task<KnownRequest?> TakeAsync(string user, string fingerprint) => OnAsync(r => r.TakeAsync(user, "k1", fingerprint));

        var together = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => TakeAsync("ann", "f1")));
        Assert.Single(together, known => known is null);
        Assert.All(together.OfType<KnownRequest>(), known => Assert.Equal(new KnownRequest("f1", null), known));
        Assert.Null(await TakeAsync("bob", "f2"));   // the key of another user is another key

        var answer = new KeptAnswer(201, "/api/v1/shop/item/1", "\"AAAA\"", """{"name":"قلم"}""");
        await OnAsync(async r => { await r.KeepAsync("ann", "k1", answer); await r.ReleaseAsync("bob", "k1"); return 0; });
        Assert.Equal(new KnownRequest("f1", answer), await TakeAsync("ann", "other"));
        Assert.Null(await TakeAsync("bob", "f3"));   // a released key is free

        using (Clock.At(new Later(TimeSpan.FromHours(25))))
        {
            Assert.Null(await TakeAsync("ann", "f4"));   // past its hours the key is free, before the job comes too
            await OnAsync(async r => { await r.RemoveExpiredAsync(); return 0; });
        }
        await using var left = sql.NewContext();
        Assert.Equal(["f4"], await left.IdempotentRequests.Select(r => r.Fingerprint).ToListAsync());
        Assert.False(await left.AuditLogs.AnyAsync(a => a.EntityName == "IdempotentRequest"));
    }

    private sealed class Later(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + by;
    }
}
