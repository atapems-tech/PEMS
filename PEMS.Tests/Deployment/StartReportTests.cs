using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Seed;

namespace PEMS.Tests.Deployment;

/// <summary>
/// SCRUM-1359 (docs/guidelines/05, "A restart applies everything"): the report of a start (each step with its time and what it applied, one last line, and a stopped start that names its
/// step and says a restart is enough) and the pure rules of the start lock. The lock itself against a real server: <see cref="StartLockSqlTests"/>.
/// </summary>
public class StartReportTests
{
    private sealed class Lines : ILogger
    {
        public List<(LogLevel Level, string Text)> Written { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Written.Add((logLevel, formatter(state, exception)));
    }

    /// <summary>A clock that moves one second at every reading, so a step takes exactly one second.</summary>
    private static Func<TimeSpan> Ticking()
    {
        var read = 0;
        return () => TimeSpan.FromSeconds(read++);
    }

    [Fact]
    public async Task A_start_reports_every_step_in_order_with_its_time_and_what_it_applied()
    {
        var log = new Lines();
        var report = new StartReport(log, Ticking());

        await report.RunAsync("database", () => Task.FromResult<string?>("Database updated (2 migration(s) applied)."));
        await report.RunAsync("identity", () => Task.CompletedTask);
        await report.RunAsync("system definitions", () => Task.FromResult<string?>("0 created, 7 upgraded"));

        Assert.Equal(new[] { "database", "identity", "system definitions" }, report.Steps.Select(s => s.Name).ToArray());
        Assert.All(report.Steps, s => Assert.False(s.Failed));
        Assert.Null(report.Steps[1].Applied);
        Assert.Equal(
            "Start finished in 3.0 s (3 steps): database 1.0 s (Database updated (2 migration(s) applied).); identity 1.0 s; system definitions 1.0 s (0 created, 7 upgraded)",
            report.Summary());
        Assert.Equal(3, log.Written.Count(l => l.Level == LogLevel.Information && l.Text.StartsWith("Start step ", StringComparison.Ordinal)));
        Assert.Contains(log.Written, l => l.Text == "Start step system definitions: 1.0 s; 0 created, 7 upgraded");
    }

    [Fact]
    public async Task A_step_that_throws_is_named_with_the_steps_done_and_the_start_still_stops()
    {
        var log = new Lines();
        var report = new StartReport(log, Ticking());
        await report.RunAsync("database", () => Task.CompletedTask);

        Func<Task> bad = () => throw new InvalidOperationException("screen x: the key is not valid.");
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => report.RunAsync("system definitions", bad));

        Assert.Equal("screen x: the key is not valid.", thrown.Message);
        Assert.True(report.Steps[^1].Failed);
        var error = Assert.Single(log.Written, l => l.Level == LogLevel.Error).Text;
        Assert.StartsWith("Start stopped in step 'system definitions' after 2.0 s: screen x: the key is not valid.", error, StringComparison.Ordinal);
        Assert.Contains("Steps done before it: database.", error, StringComparison.Ordinal);
        Assert.Contains("No manual database step is needed.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_step_is_not_reported_as_a_failure_of_the_start()
    {
        var log = new Lines();
        var report = new StartReport(log, Ticking());

        Func<Task> cancelled = () => throw new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => report.RunAsync("seeders", cancelled));

        Assert.Empty(report.Steps);
        Assert.DoesNotContain(log.Written, l => l.Level == LogLevel.Error);
    }

    [Fact]
    public void The_definitions_step_says_what_it_shipped()
        => Assert.Equal("1 created, 7 upgraded, 831 unchanged, 2 kept as customized, 3 owned by customers",
            SystemDefinitionSeeder.Describe(new DefinitionShipResult(1, 7, 831, 2, 3, [])));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_lock_is_held_when_it_was_granted_at_once_or_after_waiting(int code)
        => Assert.Null(StartLock.Refusal(code, TimeSpan.FromMinutes(10)));

    [Theory]
    [InlineData(-1, "another instance has been starting on this database for more than 10 minute(s)")]
    [InlineData(-2, "cancelled")]
    [InlineData(-3, "deadlock victim")]
    [InlineData(-999, "sp_getapplock returned -999")]
    public void A_lock_that_was_not_granted_says_why_and_that_nothing_was_changed(int code, string expected)
    {
        var refusal = StartLock.Refusal(code, TimeSpan.FromMinutes(10));

        Assert.NotNull(refusal);
        Assert.Contains(expected, refusal, StringComparison.Ordinal);
        Assert.EndsWith("nothing was changed by this start.", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_sql_server_there_is_no_lock_and_the_start_goes_on()
    {
        await using var none = await StartLock.AcquireAsync((string?)null, null, null);
        Assert.False(none.Held);

        await using var db = new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseInMemoryDatabase("start-lock-" + Guid.NewGuid().ToString("N")).Options);
        await using var memory = await StartLock.AcquireAsync(db, StartLockOptions.Default, null);
        Assert.False(memory.Held);
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_gives_no_lock_and_does_not_stop_the_start()
    {
        // nothing listens on port 1 of this machine: the connection is refused before any sign-in
        await using var none = await StartLock.AcquireAsync("Server=127.0.0.1,1;Database=none;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True", StartLockOptions.Default, null);
        Assert.False(none.Held);
    }

    /// <summary>
    /// A change of the EF model with no migration (an entity taken out of the context, a changed column) stops every start: EF Core refuses to migrate while the model differs from its
    /// snapshot. No connection is opened here: the model is compared with the snapshot of the migrations assembly. The fix is a migration (an empty one that only moves the snapshot
    /// when the table stays, as Scrum1250ForgetVdrTables).
    /// </summary>
    [Fact]
    public void The_ef_model_has_no_change_that_lacks_a_migration()
    {
        var options = new DbContextOptionsBuilder<PEMSDbContext>()
            .UseSqlServer("Server=localhost;Database=NOPE;Trusted_Connection=True;TrustServerCertificate=True").Options;
        using var ctx = new PEMSDbContext(options);

        Assert.False(ctx.Database.HasPendingModelChanges(),
            "the EF model differs from the last migration's snapshot: add a migration (dotnet ef migrations add), or the application does not start on any database");
    }

    [Fact]
    public void One_resource_serves_every_step_and_the_lock_belongs_to_its_session()
    {
        Assert.Equal("PEMS:start", StartLock.Resource);
        Assert.Contains("@LockOwner = N'Session'", StartLock.AcquireSql, StringComparison.Ordinal);
        Assert.Contains("@LockMode = N'Exclusive'", StartLock.AcquireSql, StringComparison.Ordinal);
        Assert.Contains("@LockOwner = N'Session'", StartLock.ReleaseSql, StringComparison.Ordinal);
    }
}
