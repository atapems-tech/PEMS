using System.Collections.Concurrent;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// Writes to the log each expression of a definition that broke while it ran, also where the engine goes on without its result (a condition that does not hold,
/// a value that stays empty). One line for an expression and a kind of fault, until the program starts again.
/// </summary>
public sealed class BrokenExpressionLog(ILogger<BrokenExpressionLog> log) : IHostedService
{
    private readonly ConcurrentDictionary<(string? Expression, string Code), bool> _told = new();

    public Task StartAsync(CancellationToken ct)
    {
        CompiledExpression.Broke += Tell;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        CompiledExpression.Broke -= Tell;
        return Task.CompletedTask;
    }

    private void Tell(ExpressionException fault)
    {
        if (_told.TryAdd((fault.Expression, fault.Code), true))
            log.LogWarning("The expression {Expression} could not be worked out ({Code}): {Reason}", fault.Expression, fault.Code, fault.Message);
    }
}
