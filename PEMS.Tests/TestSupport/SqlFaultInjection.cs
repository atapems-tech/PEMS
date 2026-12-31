using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>An injected transient error, retried only by <see cref="TestRetryingStrategy"/>. A simulation, not a real loss of the network.</summary>
public sealed class InjectedTransientException : Exception
{
    public InjectedTransientException(string message) : base(message) { }
}

/// <summary>
/// The SqlServerRetryingExecutionStrategy of production with few retries and almost no delay, which counts the injected error as transient. The code inside
/// strategy.ExecuteAsync is the one of production.
/// </summary>
public sealed class TestRetryingStrategy : SqlServerRetryingExecutionStrategy
{
    public TestRetryingStrategy(ExecutionStrategyDependencies dependencies, int maxRetryCount = 3) : base(dependencies, maxRetryCount) { }

    protected override bool ShouldRetryOn(Exception exception) => exception is InjectedTransientException || base.ShouldRetryOn(exception);

    protected override TimeSpan? GetNextDelay(Exception lastException)
        => base.GetNextDelay(lastException) is null ? null : TimeSpan.FromMilliseconds(5);
}

/// <summary>What the interceptors of one scenario share (a commit that is not certain).</summary>
public sealed class CommitProbe
{
    /// <summary>How many times to throw after the real commit (its confirmation is lost).</summary>
    public int ThrowAfterRealCommit;
    /// <summary>How many times to throw before the real commit (it never happens).</summary>
    public int ThrowBeforeRealCommit;
    /// <summary>After the first failed commit, this many reads fail with a transient error (the next tries of the strategy).</summary>
    public int TransientReadFailuresAfterCommitFailure;
    /// <summary>When the transient errors are used up, every further read fails with a lasting error (the check is impossible).</summary>
    public bool FailReadsNonTransientAfterBudget;

    public int CommitCalls;            // how many times EF called CommitAsync (Committing)
    public int RealCommits;            // how many commits SQL Server really made (Committed)
    public bool CommitFailureTriggered;
    public int ReadFailuresInjected;
}

public sealed class CommitFaultInterceptor : DbTransactionInterceptor
{
    private readonly CommitProbe _probe;
    public CommitFaultInterceptor(CommitProbe probe) => _probe = probe;

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        _probe.CommitCalls++;
        if (_probe.ThrowBeforeRealCommit > 0)
        {
            _probe.ThrowBeforeRealCommit--;
            _probe.CommitFailureTriggered = true;
            throw new InjectedTransientException("injected: commit request failed before reaching the server");
        }
        return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _probe.RealCommits++;
        if (_probe.ThrowAfterRealCommit > 0)
        {
            _probe.ThrowAfterRealCommit--;
            _probe.CommitFailureTriggered = true;
            throw new InjectedTransientException("injected: the commit succeeded but its acknowledgement was lost (simulated)");
        }
        return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
    }
}

public sealed class ReadFaultInterceptor : DbCommandInterceptor
{
    private readonly CommitProbe _probe;
    public ReadFaultInterceptor(CommitProbe probe) => _probe = probe;

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (_probe.CommitFailureTriggered)
        {
            if (_probe.TransientReadFailuresAfterCommitFailure > 0)
            {
                _probe.TransientReadFailuresAfterCommitFailure--;
                _probe.ReadFailuresInjected++;
                throw new InjectedTransientException("injected: connection lost after the commit attempt");
            }
            if (_probe.FailReadsNonTransientAfterBudget)
            {
                _probe.ReadFailuresInjected++;
                throw new InvalidOperationException("injected: verification read unavailable");
            }
        }
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>Fails the n-th physical save: 1 = A business data, 2 = B general AuditLog, 3 = C event, 4 = D general AuditLog of the event.</summary>
public sealed class NthSaveFaultInterceptor : SaveChangesInterceptor
{
    private Func<Exception>? _factory;
    public int Calls;
    public int FailOn;

    public void Arm(int failOn, Func<Exception>? factory = null)
    {
        Calls = 0;
        FailOn = failOn;
        _factory = factory ?? (() => new DbUpdateException("injected failure"));
    }

    public void Disarm() { Calls = 0; FailOn = 0; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (FailOn > 0 && Calls == FailOn) throw _factory!();
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

/// <summary>A strategy without retry: every exception, also a raw SqlException of a lost connection, reaches the caller unchanged.</summary>
public sealed class NoRetryStrategy : ExecutionStrategy
{
    public NoRetryStrategy(ExecutionStrategyDependencies dependencies) : base(dependencies, 0, TimeSpan.Zero) { }
    protected override bool ShouldRetryOn(Exception exception) => false;
}

/// <summary>A test strategy that counts every SqlException as transient; only for a really lost connection on the throw-away database.</summary>
public sealed class RetryAnySqlExceptionStrategy : SqlServerRetryingExecutionStrategy
{
    public RetryAnySqlExceptionStrategy(ExecutionStrategyDependencies dependencies, int maxRetryCount = 3) : base(dependencies, maxRetryCount) { }
    protected override bool ShouldRetryOn(Exception exception) => exception is Microsoft.Data.SqlClient.SqlException || base.ShouldRetryOn(exception);
    protected override TimeSpan? GetNextDelay(Exception lastException)
        => base.GetNextDelay(lastException) is null ? null : TimeSpan.FromMilliseconds(5);
}

/// <summary>
/// Really cuts the connection: just before the commit is sent, the session of this connection is ended with KILL (one session, not the service). Guards: the
/// session belongs to the expected throw-away database, is a user process and is not the managing connection itself; otherwise no KILL runs. It shows a
/// real SqlException and the rollback on the server; it does not show "committed on the server, but the confirmation was lost".
/// </summary>
public sealed class KillSessionAtCommitInterceptor : DbTransactionInterceptor
{
    private readonly string _masterConnectionString;
    private readonly string _expectedDatabase;
    public int KillBudget = 1;
    public int Kills;
    public string? LastCommitFailure;

    public KillSessionAtCommitInterceptor(string masterConnectionString, string expectedDatabase)
    {
        _masterConnectionString = masterConnectionString;
        _expectedDatabase = expectedDatabase;
    }

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (KillBudget > 0 && transaction is Microsoft.Data.SqlClient.SqlTransaction sqlTx && sqlTx.Connection is { } conn)
        {
            KillBudget--;
            await SessionKiller.KillAsync(_masterConnectionString, _expectedDatabase, conn.ServerProcessId, cancellationToken);
            Kills++;
        }
        return await base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }

    public override Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Action == "Commit")
            LastCommitFailure = eventData.Exception.GetType().FullName + (eventData.Exception is Microsoft.Data.SqlClient.SqlException se ? $" (number {se.Number})" : "");
        return base.TransactionFailedAsync(transaction, eventData, cancellationToken);
    }
}

/// <summary>
/// P0.5: ends one SQL Server session with KILL, only when it belongs to the expected throw-away database, is a user session and is not the managing
/// connection itself. The SQL Server service is never touched.
/// </summary>
public static class SessionKiller
{
    public static async Task KillAsync(string masterConnectionString, string expectedDatabase, int spid, CancellationToken cancellationToken = default)
    {
        await using var master = new Microsoft.Data.SqlClient.SqlConnection(masterConnectionString);
        await master.OpenAsync(cancellationToken);
        await using (var check = master.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE session_id = @s AND is_user_process = 1 AND DB_NAME(database_id) = @d AND session_id <> @@SPID";
            check.Parameters.AddWithValue("@s", spid);
            check.Parameters.AddWithValue("@d", expectedDatabase);
            if ((int)(await check.ExecuteScalarAsync(cancellationToken))! != 1)
                throw new InvalidOperationException($"Refusing to KILL session {spid}: it does not belong to the expected disposable database.");
        }
        await using var kill = master.CreateCommand();
        kill.CommandText = $"KILL {spid}";      // spid is a whole number (SqlConnection.ServerProcessId), not input of a user
        await kill.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>
/// P0.5: a transaction in progress on a session of its own, which holds a given application lock (and may insert a contract without commit). It plays the
/// original transaction that has not ended: it is committed, rolled back, or its session is ended with KILL. The session and the lock are real; only the
/// role is simulated.
/// </summary>
public sealed class InFlightHolder : IAsyncDisposable
{
    private readonly PEMSDbContext _ctx;
    private readonly string _master;
    private readonly string _database;
    private Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? _tx;
    public int Spid { get; private set; }

    private InFlightHolder(PEMSDbContext ctx, string master, string database) { _ctx = ctx; _master = master; _database = database; }

    public static async Task<InFlightHolder> StartAsync(DisposableSqlDatabase db, string lockResource, Contract? uncommittedContract = null)
    {
        // no strategy with retries (the SqlServer default), so a transaction of our own is allowed
        var options = new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(db.ConnectionString).Options;
        var ctx = new TestTables(options);
        var master = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(db.ConnectionString) { InitialCatalog = "master" }.ConnectionString;
        var holder = new InFlightHolder(ctx, master, db.Name);
        holder._tx = await ctx.Database.BeginTransactionAsync();
        holder.Spid = ((Microsoft.Data.SqlClient.SqlConnection)ctx.Database.GetDbConnection()).ServerProcessId;
        var granted = await ctx.Database.SqlQueryRaw<int>(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = {0}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0; SELECT @r AS Value;",
            lockResource).ToListAsync();
        if (granted.Count != 1 || granted[0] < 0) throw new InvalidOperationException("The holder could not take the application lock.");
        if (uncommittedContract != null)
        {
            ctx.Set<Contract>().Add(uncommittedContract);
            await ctx.SaveChangesAsync();          // inserted without commit, kept in the open transaction
        }
        return holder;
    }

    public Task CommitAsync() => _tx!.CommitAsync();

    public Task KillSessionAsync() => SessionKiller.KillAsync(_master, _database, Spid);

    public async ValueTask DisposeAsync()
    {
        try { if (_tx != null) await _tx.DisposeAsync(); } catch { /* the session may have been ended */ }
        try { await _ctx.DisposeAsync(); } catch { }
    }
}

/// <summary>
/// P0.5: holds the first read after a failed commit once (here the read lock of the check) and runs the callback, to make "the original transaction is still
/// open" just before the check.
/// </summary>
public sealed class FirstReaderAfterCommitFailureHook : DbCommandInterceptor
{
    private readonly CommitProbe _probe;
    private readonly Func<Task> _onFirst;
    private int _fired;
    public FirstReaderAfterCommitFailureHook(CommitProbe probe, Func<Task> onFirst) { _probe = probe; _onFirst = onFirst; }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (_probe.CommitFailureTriggered && Interlocked.Exchange(ref _fired, 1) == 0)
            await _onFirst();
        return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}
