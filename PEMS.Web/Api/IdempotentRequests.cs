using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Api;

/// <summary>The first answer to a create that carried an <c>Idempotency-Key</c>.</summary>
public sealed record KeptAnswer(int Status, string? Location, string? ETag, string? Body);

/// <summary>What is known of a key: the request it came with and its answer; without one that request still runs, or its server stopped.</summary>
public sealed record KnownRequest(string Fingerprint, KeptAnswer? Answer);

/// <summary>The creates with an <c>Idempotency-Key</c>, one key of one user each.</summary>
public interface IIdempotentRequests
{
    /// <summary>Null when the key is free and now belongs to this request; else what is known of it.</summary>
    Task<KnownRequest?> TakeAsync(string user, string key, string fingerprint);
    Task KeepAsync(string user, string key, KeptAnswer answer);
    Task ReleaseAsync(string user, string key);
}

/// <summary>How long a key is known.</summary>
public sealed record IdempotencySettings(int Hours);

/// <summary>The keys in the database, so they outlive a restart and hold on every server. They go past the change tracker: an answer is no record of the
/// audit log.</summary>
public sealed class IdempotentRequests(PEMSDbContext db, IdempotencySettings settings) : IIdempotentRequests
{
    public async Task<KnownRequest?> TakeAsync(string user, string key, string fingerprint)
    {
        var now = Clock.UtcNow;
        await db.IdempotentRequests.Where(Of(user, key)).Where(r => r.ExpiresAtUtc <= now).ExecuteDeleteAsync();
        // the lock on the place of the key lets only one of two requests add it
        var taken = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO [IdempotentRequests] ([UserName], [IdempotencyKey], [Fingerprint], [CreatedAtUtc], [ExpiresAtUtc])
            SELECT {user}, {key}, {fingerprint}, {now}, {now.AddHours(settings.Hours)}
            WHERE NOT EXISTS (SELECT 1 FROM [IdempotentRequests] WITH (UPDLOCK, HOLDLOCK) WHERE [UserName] = {user} AND [IdempotencyKey] = {key})
            """);
        if (taken > 0) return null;
        var row = await db.IdempotentRequests.AsNoTracking().FirstOrDefaultAsync(Of(user, key));
        return new(row?.Fingerprint ?? fingerprint, row?.Status is { } status ? new(status, row.Location, row.ETag, row.Body) : null);
    }

    public Task KeepAsync(string user, string key, KeptAnswer answer) => db.IdempotentRequests.Where(Of(user, key)).ExecuteUpdateAsync(row => row
        .SetProperty(r => r.Status, (int?)answer.Status).SetProperty(r => r.Location, answer.Location).SetProperty(r => r.ETag, answer.ETag)
        .SetProperty(r => r.Body, answer.Body));

    public Task ReleaseAsync(string user, string key) => db.IdempotentRequests.Where(Of(user, key)).ExecuteDeleteAsync();

    /// <summary>The recurring job: the keys past their time go.</summary>
    public async Task RemoveExpiredAsync()
    {
        var now = Clock.UtcNow;
        await db.IdempotentRequests.Where(r => r.ExpiresAtUtc <= now).ExecuteDeleteAsync();
    }

    private static Expression<Func<IdempotentRequest, bool>> Of(string user, string key) => r => r.UserName == user && r.IdempotencyKey == key;
}
