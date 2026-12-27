using Microsoft.Extensions.Logging;
using PEMS.Application.Expressions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>An expression that breaks while it runs is told once to the log, also when the caller goes on without its result; failed side work is logged and does not throw.</summary>
public sealed class BrokenExpressionLogTests
{
    [Fact]
    public async Task A_broken_expression_is_logged_once()
    {
        const string source = "values.brokenOnce * 2 > 1";
        var lines = new Lines();
        var log = new BrokenExpressionLog(lines);
        await log.StartAsync(default);
        for (var run = 0; run < 3; run++)
            Assert.Throws<ExpressionException>(() => ExpressionCompiler.Compile(source).EvaluateCondition(new(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["brokenOnce"] = "x" } }, default)));
        await log.StopAsync(default);
        Assert.Single(lines.Told, line => line.Contains(source, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Failed_side_work_does_not_throw()
    {
        Assert.False(await SideWork.TryAsync(null, "A test", () => throw new InvalidOperationException()));
        Assert.True(await SideWork.TryAsync(null, "A test", () => Task.CompletedTask));
    }

    private sealed class Lines : ILogger<BrokenExpressionLog>
    {
        public List<string> Told { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? fault, Func<TState, Exception?, string> text)
        {
            lock (Told) Told.Add(text(state, fault));
        }
    }
}
