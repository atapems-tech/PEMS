using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-767: the one transaction of a record or model-flow write. The product connects with EnableRetryOnFailure, which refuses every command inside a transaction opened outside the context's
/// execution strategy, so the engine never calls BeginTransactionAsync itself. Inside a transaction that is already open (an <c>action.steps</c>, a publish) the body joins it and the caller commits.
/// </summary>
internal static class RecordTransaction
{
    /// <summary>
    /// Runs <paramref name="body"/> in its own transaction and commits when <paramref name="commit"/> says so; else, or when the body throws, everything is rolled back. The body runs once: it may
    /// have filled the caller's row (id, number) or queued a message, so a transient failure is given to the caller and not repeated here.
    /// </summary>
    public static async Task<T> RunAsync<T>(PEMSDbContext db, Func<Task<T>> body, Func<T, bool> commit, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null) return await body();
        ExceptionDispatchInfo? failure = null;
        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            try
            {
                await using var own = await db.Database.BeginTransactionAsync(ct);
                var done = await body();
                // SCRUM-1250: the knowledge-base entries of the committed writes go to the indexer
                if (commit(done)) { await own.CommitAsync(ct); RecordIndexPending.Release(db); ActionAfterCommit.Release(db); }
                else { RecordIndexPending.Discard(db); ActionAfterCommit.Discard(db); }
                return done;
            }
            catch (Exception e)
            {
                RecordIndexPending.Discard(db);
                ActionAfterCommit.Discard(db);
                failure = ExceptionDispatchInfo.Capture(e);
                return default!;
            }
        });
        failure?.Throw();
        return result;
    }

    /// <summary>The body answers an outcome: committed when it is ok.</summary>
    public static Task<ActionOutcome> RunAsync(PEMSDbContext db, Func<Task<ActionOutcome>> body, CancellationToken ct) => RunAsync(db, body, o => o.Ok, ct);
}
