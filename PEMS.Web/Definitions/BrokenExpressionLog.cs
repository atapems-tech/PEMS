using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>Writes to the log each expression of a definition that broke while it ran, also where the engine goes on without its result (a condition that does
/// not hold, a value that stays empty), by <see cref="BrokenConditions.Told"/>: once a start.</summary>
public sealed class BrokenExpressionLog : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        CompiledExpression.Broke += BrokenConditions.Told;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        CompiledExpression.Broke -= BrokenConditions.Told;
        return Task.CompletedTask;
    }
}
