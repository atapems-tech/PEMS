using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// the run of action.steps: the steps in order, in one transaction unless the definition says otherwise, and what is kept for a refusal
public sealed partial class StepsAction
{
    private async Task<string?> ActorAsync(string source, string? userName, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(userName)) return null;
        using var handle = ActionScope.Open(services.GetRequiredService<IServiceScopeFactory>());
        var db = handle.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var id = source == ContextEmployee
            ? await db.Users.Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct)
            : await db.Users.Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        return id?.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// This action is a step of another one: what it kept for its refusal is written after the rollback of that one, in a scope of its own.
    /// </summary>
    private void KeepForCaller(Func<Task> step)
    {
        if (services.GetService(typeof(IServiceScopeFactory)) is not IServiceScopeFactory scopes) return;
        using var scope = ActionScope.Open(scopes);
        ActionAfterRollback.Hold(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), async () =>
        {
            using var own = scopes.CreateScope();
            using var _ = ActionScope.Enter(own.ServiceProvider);
            await step();
        });
    }

    /// <summary><c>"failure": { fa, en }</c>, the refusal when the database could not save the steps and all of them were rolled back.</summary>
    public const string Failure = "failure";

    private static TranslatableText? FailureOf(JsonObject? parameters) => parameters?[Failure]?.Deserialize<TranslatableText>(PemsJson.Options);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var steps = invocation.Parameters?["steps"] as JsonArray ?? [];
        var useTransaction = invocation.Parameters?["transaction"] is not JsonValue tv || !tv.TryGetValue<bool>(out var flag) || flag;
        var handlers = Handlers();
        var kept = new List<Func<Task>>();

        async Task<ActionOutcome> RunSteps()
        {
            kept.Clear();   // a repeated transaction starts again
            var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
            ActionOutcome? last = null;
            ActionSecret? secret = null;   // the value a step shows once is shown by the action
            foreach (var node in steps.OfType<JsonObject>())
            {
                var handler = handlers[Str(node["handler"])!];
                try { if (!Runs(Str(node["when"]), invocation.Values, returned)) continue; }   // skipped, not refused
                catch (PEMS.Application.Expressions.ExpressionException e)
                {
                    var step = $"the step {Str(node["as"]) ?? handler.Key} of an action";
                    return BrokenConditions.Refused(services, e, step, invocation.Values.GetValueOrDefault("id"));
                }
                if (!DefinitionRoles.HasOne(handler.AllowedRoles, invocation.Roles))
                    return ActionOutcome.NotPermitted;

                var values = await ValuesOfAsync(node, invocation, returned, ct);
                var call = invocation with { Values = values, Parameters = node["parameters"] as JsonObject };
                if (On(node[AfterRefusal])) { kept.Add(() => handler.ExecuteAsync(call, ct)); continue; }
                var outcome = await handler.ExecuteAsync(call, ct);
                if (!outcome.Ok) return outcome;                      // the first refusal stops everything; the transaction is rolled back by the runner
                var alias = Str(node["as"]);
                if (alias is not null && outcome.Returned is not null)
                    foreach (var (key, value) in outcome.Returned) returned[alias + "." + key] = value;
                last = outcome;
                secret ??= outcome.Secret;
            }
            return ActionOutcome.Done(last?.Message, last?.Redirect, returned) with { Secret = secret };
        }

        var nested = ActionScope.Running;
        ActionOutcome result;
        try { result = useTransaction && !nested ? await transaction.RunAsync(RunSteps, ct) : await RunSteps(); }
        catch (Exception e) when (useTransaction && !nested && FailureOf(invocation.Parameters) is not null && WriteConflicts.IsFailedSave(e))
        {
            services.GetService<ILogger<StepsAction>>()?.LogError(e, "The steps of an action could not be saved; they were rolled back.");
            result = ActionOutcome.Refused(FailureOf(invocation.Parameters)!);
        }
        if (result.Ok) return result;
        foreach (var step in kept)
            if (nested) KeepForCaller(step);
            else await SideWork.TryAsync(services.GetService<ILoggerFactory>(), "A step after a refusal", step);
        return result;
    }

    /// <summary>The values a step gets: the posted ones, and each of its <c>values</c> from its source (see the head of <see cref="StepsAction"/>).</summary>
    private async Task<Dictionary<string, string?>> ValuesOfAsync(JsonObject node, ActionInvocation invocation,
        Dictionary<string, string?> returned, CancellationToken ct)
    {
        var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal);
        foreach (var (target, source) in node["values"] as JsonObject ?? [])
        {
            var text = Str(source) ?? "";
            values[target] = text.StartsWith("literal:", StringComparison.Ordinal) ? text[8..]
                : StepTexts.Is(text) ? StepTexts.Compose(text, invocation.Values, returned)
                : text.StartsWith("step:", StringComparison.Ordinal) ? returned.GetValueOrDefault(text[5..])
                : text == ContextUserName ? invocation.UserName
                : text is ContextEmployee or ContextUserId ? await ActorAsync(text, invocation.UserName, ct)
                : invocation.Values.GetValueOrDefault(text[6..]);
        }
        return values;
    }
}
