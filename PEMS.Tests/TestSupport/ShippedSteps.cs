using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1350: runs a shipped <c>action.steps</c> over an in-memory database: the engine's step runner, expressions and refusals, with <see cref="InMemoryRecordSteps"/> in place of the SQL. Every right is given.</summary>
public static class ShippedSteps
{
    private sealed class Allowed : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? asked, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class Direct : IActionTransaction
    {
        public Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct) => body();
    }

    public static async Task<ActionOutcome> RunAsync(PEMSDbContext db, JsonObject action, string userName, IReadOnlyCollection<string> roles, params (string Name, object? Value)[] values)
    {
        var parameters = (JsonObject)action["parameters"]!.DeepClone();
        var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionAccess>(new Allowed())
            .AddSingleton<IEnumerable<IActionHandler>>(sp =>
            {
                var scopes = sp.GetRequiredService<IServiceScopeFactory>();
                return [new EntityReadAction(scopes, EntityCatalog.Default()), new ValuesComputeStep(), .. InMemoryRecordSteps.All(scopes)];
            }).BuildServiceProvider();
        return await new StepsAction(services, new Direct()).ExecuteAsync(new ActionInvocation(
            values.ToDictionary(v => v.Name, v => Convert.ToString(v.Value, CultureInfo.InvariantCulture)), "en", roles, userName, parameters, null, null), default);
    }
}
