using PEMS.Application.Expressions;
using PEMS.Web.Definitions;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace PEMS.Tests.Definitions;

/// <summary>An expression that breaks while it runs is told once to the log, also when the caller goes on without its result; failed side work is logged and does not throw.</summary>
public sealed class BrokenExpressionLogTests
{
    [Fact]
    public async Task A_broken_expression_is_logged_once()
    {
        const string source = "values.brokenOnce * 2 > 1";
        var lines = new Lines();
        var (log, before) = (new BrokenExpressionLog(), Log.Logger);
        Log.Logger = new LoggerConfiguration().WriteTo.Sink(lines).CreateLogger();
        await log.StartAsync(default);
        for (var run = 0; run < 3; run++)
            BrokenConditions.Told(Assert.Throws<ExpressionException>(() => ExpressionCompiler.Compile(source).EvaluateCondition(new(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["brokenOnce"] = "x" } }, default))));   // the caller tells it too
        await log.StopAsync(default);
        Log.Logger = before;
        Assert.Single(lines.Told, line => line.Contains(source, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Failed_side_work_does_not_throw()
    {
        Assert.False(await SideWork.TryAsync(null, "A test", () => throw new InvalidOperationException()));
        Assert.True(await SideWork.TryAsync(null, "A test", () => Task.CompletedTask));
    }

    private sealed class Lines : ILogEventSink
    {
        public List<string> Told { get; } = [];
        public void Emit(LogEvent line)
        {
            lock (Told) Told.Add(line.RenderMessage());
        }
    }
}
