using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-593 (ordered steps in one transaction), SCRUM-594 (a step's result reaches the next steps and the redirect) and SCRUM-595 (step-up verification as a setting of the action).
// An action that writes several tables is ONE definition: <c>action.steps</c> runs registered handlers in order inside one database transaction; the first refusal or exception rolls everything back and
// later steps do not run. Handlers keep using their own services; they find the transaction because they open their scope through <see cref="ActionScope"/>, which hands them the ambient scope (and so the
// same DbContext) while a transaction is running. No handler and no controller is written per action.

/// <summary>The scope handlers work in: the ambient one of a running transaction, else a scope of their own.</summary>
public static class ActionScope
{
    private static readonly AsyncLocal<IServiceProvider?> Ambient = new();

    /// <summary>SCRUM-1080: whether a transaction runs already; an action run by a step of another one (action.run) works in it.</summary>
    public static bool Running => Ambient.Value is not null;

    public static ActionScopeHandle Open(IServiceScopeFactory scopes)
    {
        if (Ambient.Value is { } provider) return new ActionScopeHandle(provider, null);
        var scope = scopes.CreateScope();
        return new ActionScopeHandle(scope.ServiceProvider, scope);
    }

    /// <summary>Makes <paramref name="provider"/> the scope of every handler started inside the returned block.</summary>
    public static IDisposable Enter(IServiceProvider provider)
    {
        var previous = Ambient.Value;
        Ambient.Value = provider;
        return new Restore(previous);
    }

    private static readonly AsyncLocal<bool> Joined = new();

    /// <summary>SCRUM-1350: an action started inside the returned block works in the open transaction of <paramref name="provider"/>'s context (<see cref="EfActionTransaction"/>): the caller commits, and
    /// undoes what a refused action wrote (its savepoint).</summary>
    public static IDisposable Join(IServiceProvider provider)
    {
        var scope = Enter(provider);
        var joined = Joined.Value;
        Joined.Value = true;
        return new Leave(scope, joined);
    }

    /// <summary>Whether the running action belongs to a transaction its caller holds.</summary>
    public static bool Joins => Joined.Value;

    private sealed class Leave(IDisposable scope, bool joined) : IDisposable
    {
        public void Dispose() { Joined.Value = joined; scope.Dispose(); }
    }

    private sealed class Restore(IServiceProvider? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}

public sealed class ActionScopeHandle(IServiceProvider provider, IServiceScope? owned) : IDisposable
{
    public IServiceProvider ServiceProvider => provider;
    public void Dispose() => owned?.Dispose();
}

/// <summary>Runs a body in one transaction: it is committed when the outcome is ok and rolled back when the outcome is a refusal or the body throws.</summary>
public interface IActionTransaction
{
    Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct);
}

public sealed class EfActionTransaction(IServiceScopeFactory scopes) : IActionTransaction
{
    public async Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct)
    {
        if (ActionScope.Joins) return await body();   // SCRUM-1350: the transaction of the caller (a staged import that runs an action for its rows)
        using var scope = scopes.CreateScope();
        using var _ = ActionScope.Enter(scope.ServiceProvider);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();
        // the whole body is the unit the strategy may repeat, so a transient failure never leaves a half-written action
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // SCRUM-1350: what the steps kept for the commit (the knowledge-base entries of the written rows, the queued jobs) goes out after it and is dropped with a rollback or a failed run
            try
            {
                var outcome = await body();
                if (outcome.Ok) { await transaction.CommitAsync(ct); RecordIndexPending.Release(db); ActionAfterCommit.Release(db); ActionAfterRollback.Discard(db); }
                else { await transaction.RollbackAsync(ct); RecordIndexPending.Discard(db); ActionAfterCommit.Discard(db); await ActionAfterRollback.ReleaseAsync(db); }   // SCRUM-1350: the log of a refusal outlives the rollback
                return outcome;
            }
            catch
            {
                RecordIndexPending.Discard(db);
                ActionAfterCommit.Discard(db);
                throw;
            }
        });
    }
}

/// <summary>
/// SCRUM-1164: a handler that can say, from its parameters, which keys it returns under a prefix it owns (for example <c>before.X</c> and <c>after.X</c> of an entity update). <c>action.steps</c>
/// refuses at load a <c>step:name.before.X</c> or <c>step:name.after.X</c> source that the named step can never return. Null = the handler cannot tell (its parameters are wrong; that is reported apart).
/// </summary>
public interface IStepResultKeys
{
    IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters);
}

/// <summary>
/// <c>action.steps</c>. Parameters: <c>steps</c> (1 to 20 of <c>{ "as": "name", "handler": "key", "parameters": {...}, "values": { "target": "source" } }</c>) and <c>transaction</c> (default true).
/// A source is <c>field:name</c> (a posted value), <c>literal:text</c> or <c>step:as.key</c> (a value an earlier step returned). The values every step returned are returned by the action as <c>as.key</c>,
/// so the redirect of the action definition can use <c>{as.key}</c>. A definition may write a step shorter (SCRUM-1444): <see cref="StepShapes"/> writes it out before it comes here.
/// </summary>
public sealed class StepsAction(IServiceProvider services, IActionTransaction transaction) : IActionHandler, IAccessGate<ActionInvocation>
{
    /// <summary>SCRUM-1283: the run's check of a step's handler roles (a step runs only for a user its handler's roles allow).</summary>
    private static bool StepAllowed(IActionHandler handler, IReadOnlyCollection<string> roles)
        => handler.AllowedRoles is null || handler.AllowedRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// SCRUM-1283: the gate of the run: every step's handler roles (<see cref="StepAllowed"/>) and every step's own gate with that step's parameters (the check each step's run makes first).
    /// A step that names no registered handler is refused for the definition, not the user.
    /// </summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var handlers = Handlers();
        foreach (var node in (invocation.Parameters?["steps"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (DataSourceDefinitionKind.Str(node["handler"]) is not { } key || !handlers.TryGetValue(key, out var handler)) continue;
            if (!StepAllowed(handler, invocation.Roles)) return false;
            if (handler is IAccessGate<ActionInvocation> gate && !await gate.MayAsync(invocation with { Parameters = node["parameters"] as JsonObject }, ct)) return false;
        }
        return true;
    }

    public const string HandlerKey = "action.steps";
    /// <summary>SCRUM-1250 (wave 2): the signed-in user's employee id / user id as a step value source (a key of a record.save that is the actor).</summary>
    public const string ContextEmployee = "context:employeeId", ContextUserId = "context:userId", ContextUserName = "context:userName";
    public const int MaxSteps = 20;
    /// <summary>SCRUM-1123: <c>"afterRefusal": true</c>: the step waits, with the values it has at its place; it runs only when a later step refuses, after the rollback, so its row says who was refused and why. Its own result never changes the refusal.</summary>
    public const string AfterRefusal = "afterRefusal";
    private static readonly Regex Name = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private static readonly CatalogInputs StepProperties = CatalogInputs.Of("action:action.steps.step");

    /// <summary>SCRUM-1250 (wave 2, P14): the roots of a step's <c>when</c>: the posted values, and what the earlier steps returned (<c>steps.name.key</c>).</summary>
    public static readonly IReadOnlyCollection<string> WhenRoots = ["values", "steps"];

    /// <summary>SCRUM-1250 (wave 2, P14): whether a step with <paramref name="when"/> runs: no when = yes; a when that does not hold skips the step. SCRUM-1417: one that cannot be worked out throws.</summary>
    public static bool Runs(string? when, IReadOnlyDictionary<string, string?> posted, IReadOnlyDictionary<string, string?> returned)
    {
        if (when is null) return true;
        var steps = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in returned)
        {
            var dot = key.IndexOf('.');
            if (dot <= 0) continue;
            if (!steps.TryGetValue(key[..dot], out var of)) steps[key[..dot]] = of = new Dictionary<string, object?>(StringComparer.Ordinal);
            ((Dictionary<string, object?>)of!)[key[(dot + 1)..]] = value;
        }
        return PEMS.Application.Expressions.ExpressionCompiler.Compile(when, WhenRoots).EvaluateCondition(new PEMS.Application.Expressions.ExpressionContext(
            new Dictionary<string, object?> { ["values"] = posted.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal), ["steps"] = steps }, DateTime.Now));
    }

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private Dictionary<string, IActionHandler> Handlers()
        => services.GetServices<IActionHandler>().Where(h => h.Key != HandlerKey).ToDictionary(h => h.Key, StringComparer.Ordinal);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters?["steps"] is not JsonArray steps || steps.Count == 0) return [new("/steps", "required", "Def_Err_Required", "steps is a list of at least one step.")];
        if (steps.Count > MaxSteps) errors.Add(new("/steps", "too-many", "Def_Err_Range", $"An action has at most {MaxSteps} steps."));
        if (parameters[Failure] is { } failure) DataSourceDefinitionKind.CheckLabel(failure, "/" + Failure, errors);
        if (parameters["transaction"] is { } t && !(t is JsonValue tv && tv.TryGetValue<bool>(out _))) errors.Add(new("/transaction", "wrong-type", "Def_Err_Type", "transaction is true or false."));

        var handlers = Handlers();
        var earlier = new Dictionary<string, IReadOnlyCollection<string>?>(StringComparer.Ordinal);   // step name -> the before./after. keys it returns (SCRUM-1164), null = not checked
        for (var i = 0; i < steps.Count; i++)
        {
            var at = $"/steps/{i}";
            if (steps[i] is not JsonObject step) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A step is an object.")); continue; }
            foreach (var p in step) if (!StepProperties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a step."));
            var handlerKey = DataSourceDefinitionKind.Str(step["handler"]);
            IReadOnlyCollection<string>? returnedKeys = null;
            if (handlerKey == HandlerKey) errors.Add(new($"{at}/handler", "nested-steps", "Def_Err_Type", "A step cannot be another action.steps."));
            else if (string.IsNullOrEmpty(handlerKey)) errors.Add(new($"{at}/handler", "required", "Def_Err_Required", "A step needs a handler key."));
            else if (!handlers.TryGetValue(handlerKey, out var handler)) errors.Add(new($"{at}/handler", "unknown-handler", "Def_Err_UnknownHandler", $"'{handlerKey}' is not a registered action handler."));
            else
            {
                errors.AddRange(handler.ValidateParameters(step["parameters"] as JsonObject).Select(e => e with { Pointer = $"{at}/parameters" + e.Pointer }));
                if (handler is IStepResultKeys keyed) returnedKeys = keyed.ReturnedKeys(step["parameters"] as JsonObject);
            }

            if (step["values"] is JsonObject values)
                foreach (var (target, source) in values) CheckSource($"{at}/values/{target}", DataSourceDefinitionKind.Str(source) ?? "", earlier, errors);
            else if (step["values"] is not null) errors.Add(new($"{at}/values", "wrong-type", "Def_Err_Type", "values is an object."));
            if (step["when"] is { } when) CheckWhen($"{at}/when", when, errors);
            if (step[AfterRefusal] is { } keptFlag && !(keptFlag is JsonValue kv && kv.TryGetValue<bool>(out _)))
                errors.Add(new($"{at}/{AfterRefusal}", "wrong-type", "Def_Err_Type",
                    "afterRefusal is true or false: the step runs only when a later step refuses, after everything else was undone."));

            if (step["as"] is { } alias)
            {
                var asName = DataSourceDefinitionKind.Str(alias);
                if (asName is null || !Name.IsMatch(asName)) errors.Add(new($"{at}/as", "invalid-name", "Def_Err_Type", "as is a name of letters, digits and _, starting with a letter."));
                else if (!earlier.TryAdd(asName, returnedKeys)) errors.Add(new($"{at}/as", "duplicate", "Def_Err_Duplicate", $"The step name '{asName}' is used twice."));
            }
        }
        return errors;
    }

    // one source of the values of a step; earlier: the named steps before it, each with the before. and after. keys it returns (null = not checked)
    private static void CheckSource(string at, string text, Dictionary<string, IReadOnlyCollection<string>?> earlier, List<DefinitionFieldError> errors)
    {
        void Wrong(string message) => errors.Add(new(at, "wrong-source", "Def_Err_Type", message));
        void Unknown(string name)
            => errors.Add(new(at, "unknown-step", "Def_Err_UnknownField", $"'{name}' is not an earlier step (a step can only use the result of a step before it)."));

        if (text.StartsWith("step:", StringComparison.Ordinal))
        {
            var from = text[5..];
            var name = from.Contains('.') ? from[..from.IndexOf('.')] : from;
            if (!from.Contains('.') || from.EndsWith('.')) Wrong("A step source is step:name.key.");
            else if (!earlier.TryGetValue(name, out var keys)) Unknown(name);
            else if (keys is not null && from[(name.Length + 1)..] is var key && !keys.Contains(key)
                && (key.StartsWith("before.", StringComparison.Ordinal) || key.StartsWith("after.", StringComparison.Ordinal)))
                errors.Add(new(at, "not-readable", "Def_Err_UnknownField",
                    $"'{key}' is not returned by step '{name}': before.X and after.X name a readable property X of its entity."));
        }
        else if (StepTexts.Is(text))   // SCRUM-1250 (ERP round 1): text:..., a line composed from the posted values and the earlier steps
        {
            if (!StepTexts.Fits(text)) Wrong($"A text source is text: and 1 to {StepTexts.MaxLength} characters.");
            foreach (var unknown in StepTexts.Steps(text).Where(n => !earlier.ContainsKey(n))) Unknown(unknown);
        }
        else if (!(text.StartsWith("field:", StringComparison.Ordinal) && text.Length > 6 || text.StartsWith("literal:", StringComparison.Ordinal)
            || text is ContextEmployee or ContextUserId or ContextUserName))
            Wrong("A source is field:name, literal:text, text:line, step:name.key, context:employeeId, context:userId or context:userName.");
    }

    // SCRUM-1250 (wave 2, P14): a step with a when runs only when it holds
    private static void CheckWhen(string at, JsonNode when, List<DefinitionFieldError> errors)
    {
        if (DataSourceDefinitionKind.Str(when) is not { Length: > 0 and <= 2000 } expression)
            errors.Add(new(at, "wrong-type", "Def_Err_Type", "when is an expression over values and steps."));
        else if (!PEMS.Application.Expressions.ExpressionCompiler.TryCompile(expression, out _, out var whenError, WhenRoots))
            errors.Add(new(at, whenError!.Code, "Def_Err_Expression", whenError.Message));
    }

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

    /// <summary>SCRUM-1123: this action is a step of another one: what it kept for its refusal is written after the rollback of that one, in a scope of its own.</summary>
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

    /// <summary>SCRUM-1383: <c>"failure": { fa, en }</c>, the refusal when the database could not save the steps and all of them were rolled back.</summary>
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
            ActionSecret? secret = null;   // SCRUM-1111 (ERP finish B3): the value a step shows once is shown by the action
            foreach (var node in steps.OfType<JsonObject>())
            {
                var handler = handlers[DataSourceDefinitionKind.Str(node["handler"])!];
                try { if (!Runs(DataSourceDefinitionKind.Str(node["when"]), invocation.Values, returned)) continue; }   // SCRUM-1250 (wave 2, P14): skipped, not refused
                catch (PEMS.Application.Expressions.ExpressionException e)
                {
                    return BrokenConditions.Refused(services, e, $"the step {DataSourceDefinitionKind.Str(node["as"]) ?? handler.Key} of an action", invocation.Values.GetValueOrDefault("id"));
                }
                if (!StepAllowed(handler, invocation.Roles))
                    return ActionOutcome.Refused(TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید.")));

                var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal);
                foreach (var (target, source) in node["values"] as JsonObject ?? [])
                {
                    var text = DataSourceDefinitionKind.Str(source) ?? "";
                    values[target] = text.StartsWith("literal:", StringComparison.Ordinal) ? text[8..]
                        : StepTexts.Is(text) ? StepTexts.Compose(text, invocation.Values, returned)
                        : text.StartsWith("step:", StringComparison.Ordinal) ? returned.GetValueOrDefault(text[5..])
                        : text == ContextUserName ? invocation.UserName
                        : text is ContextEmployee or ContextUserId ? await ActorAsync(text, invocation.UserName, ct)
                        : invocation.Values.GetValueOrDefault(text[6..]);
                }
                var call = invocation with { Values = values, Parameters = node["parameters"] as JsonObject };
                if (node[AfterRefusal] is JsonValue kv && kv.TryGetValue<bool>(out var keep) && keep) { kept.Add(() => handler.ExecuteAsync(call, ct)); continue; }
                var outcome = await handler.ExecuteAsync(call, ct);
                if (!outcome.Ok) return outcome;                      // the first refusal stops everything; the transaction is rolled back by the runner
                var alias = DataSourceDefinitionKind.Str(node["as"]);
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
            else
                try { await step(); }
                catch (Exception) { /* the refusal stands; only its row is missing */ }
        return result;
    }
}

// ---- SCRUM-595: step-up verification ---------------------------------------------------------------------------------------------------------------------------------------------------

public enum StepUpStatus { Passed, Challenge, Denied }

/// <summary>What the host needs to decide a step-up: who, which protected action (for the audit), and the answer of the security key if the browser already did the ceremony.</summary>
public sealed record StepUpRequest(string? UserName, string Resource, string Action, string? AssertionJson, string? OptionsJson, string? IpAddress);

public sealed record StepUpResult(StepUpStatus Status, string? OptionsJson = null, string? Error = null);

public interface IStepUpVerifier
{
    Task<StepUpResult> VerifyAsync(StepUpRequest request, CancellationToken ct);
}

/// <summary>
/// WebAuthn step-up: without an answer the host gives the challenge to run in the browser (<see cref="StepUpStatus.Challenge"/>); with an answer it is verified; a missing key, a wrong answer or an
/// unknown user is a denial and is audited. Never an allow on an error.
/// </summary>
public sealed class WebAuthnStepUpVerifier(IServiceScopeFactory scopes) : IStepUpVerifier
{
    public async Task<StepUpResult> VerifyAsync(StepUpRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var webauthn = scope.ServiceProvider.GetRequiredService<IWebAuthnService>();
        var userId = request.UserName is null ? null : await db.Users.Where(u => u.UserName == request.UserName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (userId is null) return await DenyAsync(scope.ServiceProvider, null, request, "The signed-in user could not be identified.");

        if (string.IsNullOrWhiteSpace(request.AssertionJson) || string.IsNullOrWhiteSpace(request.OptionsJson))
        {
            if (!await webauthn.HasAnyCredentialAsync(userId.Value)) return await DenyAsync(scope.ServiceProvider, userId, request, "No security key is registered for the user.");
            var options = await webauthn.GetAssertionOptionsJsonAsync(userId.Value);
            return options is null ? await DenyAsync(scope.ServiceProvider, userId, request, "No challenge could be created.") : new StepUpResult(StepUpStatus.Challenge, options);
        }
        try
        {
            var (success, error, _) = await webauthn.CompleteAssertionAsync(userId.Value, request.AssertionJson, request.OptionsJson);
            if (!success) return await DenyAsync(scope.ServiceProvider, userId, request, error ?? "The security key answer was not accepted.");
            await RecordPassAsync(db, userId.Value, request);
            return new StepUpResult(StepUpStatus.Passed);
        }
        catch (Exception) { return await DenyAsync(scope.ServiceProvider, userId, request, "The security key answer could not be verified."); }
    }

    /// <summary>SCRUM-819: a passed confirmation is audited too (the former sensitive-action check wrote a record for every attempt, allowed or denied). A failure to write is not an allow and not a denial: the confirmation itself stands.</summary>
    private static async Task RecordPassAsync(PEMSDbContext db, int userId, StepUpRequest request)
    {
        try
        {
            db.AuthorizationAuditLogs.Add(new PEMS.Domain.Entities.AuthorizationAuditLog
            {
                UserId = userId, ResourceName = request.Resource, ActionName = request.Action, Decision = PEMS.Application.DTOs.AccessDecisionReason.Allow.ToString(),
                Reason = "Step-up: security key confirmation passed", IpAddress = request.IpAddress, Timestamp = DateTime.Now
            });
            await db.SaveChangesAsync();
        }
        catch (Exception) { db.ChangeTracker.Clear(); }
    }


    private static async Task<StepUpResult> DenyAsync(IServiceProvider services, int? userId, StepUpRequest request, string reason)
    {
        try { await services.GetRequiredService<IAccessControlService>().RecordDenialAsync(userId, request.Resource, request.Action, null, request.IpAddress, PEMS.Application.DTOs.AccessDecisionReason.DeniedByPolicy, "Step-up: " + reason); }
        catch (Exception) { /* an audit failure never becomes an allow */ }
        return new StepUpResult(StepUpStatus.Denied, Error: reason);
    }
}
