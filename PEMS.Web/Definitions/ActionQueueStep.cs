using System.Text.Json.Nodes;
using Hangfire;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1374 (batch B10): action.queue (a step): runs another action of the store in the background, after the calling action is committed, so slow work (an analysis of a file) does not hold the user:
//   { "handler": "action.queue", "parameters": { "action": "scan-read", "pass": ["id"] }, "values": { "id": "step:file.id" } }
// pass names the values of the step the other action is given (nothing else of the form goes along). The action runs as the user who queued it, with the roles they had then, in a transaction
// of its own; whether the user may run it is asked now, so a queued action is never one its user could not run, and asked again by the run. A rolled-back caller queues nothing. An action that asks for
// a security key cannot be queued.
// "failed": "scan-failed" names the action that is run when the queued one is refused or breaks: it is given the same values and reason, so the record shows what happened. Without it the reason is in
// the log only.
// "tries": 3 (1 to 5, 1 when left out; SCRUM-1386) runs an action that broke again, after 5 and 10 minutes, before failed is run: a database that was locked for a moment needs no person. Each run starts
// clean (what a broken run wrote is undone). A refusal is an answer: it is never tried again.

public sealed class ActionQueueStep(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "action.queue";
    private const int MaxTries = 5;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:action.queue");
    private static readonly TranslatableText NotSetUp = TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است."));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in Properties.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of action.queue."));
        if (!Slug.IsValid(EntityJson.Str(parameters?["action"]))) errors.Add(new("/action", "required", "Def_Err_Required", "action is the key of the action to run."));
        if (parameters?["failed"] is { } failed && !Slug.IsValid(EntityJson.Str(failed))) errors.Add(new("/failed", "wrong-type", "Def_Err_Type", "failed is the key of the action that notes a failure."));
        if (parameters?["tries"] is not null && Tries(parameters) is < 1 or > MaxTries) errors.Add(new("/tries", "wrong-type", "Def_Err_Type", "tries is how often a run that broke is started, 1 to 5."));
        if (parameters?["pass"] is not JsonArray pass || pass.Count is 0 or > 20 || EntityJson.Names(pass).Count != pass.Count) errors.Add(new("/pass", "required", "Def_Err_Required", "pass is the list of 1 to 20 values the action is given."));
        return errors;
    }

    /// <summary>How often a run that broke is started; 1 when left out, 0 for a value that is not a number.</summary>
    private static int Tries(JsonObject parameters) => parameters["tries"] is not { } node ? 1 : node is JsonValue v && v.TryGetValue<int>(out var tries) ? tries : 0;

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str(invocation.Parameters?["action"]) is not { } key) return false;
        ActionRunStep.StartFresh();   // the queued action begins on its own, also when it is queued by an action that another one runs
        using var scope = ActionScope.Open(scopes);
        return await scope.ServiceProvider.GetRequiredService<ActionExecutor>().AccessAsync(key, invocation, ct: ct) == ActionAccess.Allowed;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (ValidateParameters(invocation.Parameters).Count > 0) return ActionOutcome.Refused(NotSetUp);
        if (!await MayAsync(invocation, ct)) return ActionOutcome.Refused(TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید.")));
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var key = EntityJson.Str(invocation.Parameters!["action"])!;
        if (services.GetService<IBackgroundJobClient>() is not { } jobs || (await services.GetRequiredService<ActionExecutor>().ResolveAsync(key, ct: ct))?["stepUp"] is not null) return ActionOutcome.Refused(NotSetUp);

        var values = EntityJson.Names(invocation.Parameters["pass"]).ToDictionary(n => n, n => invocation.Values.GetValueOrDefault(n), StringComparer.Ordinal);
        var (culture, roles, userName, failed) = (invocation.Culture, invocation.Roles.ToArray(), invocation.UserName, EntityJson.Str(invocation.Parameters["failed"]));
        var tries = Tries(invocation.Parameters);
        ActionAfterCommit.Run(services.GetRequiredService<PEMSDbContext>(), () => jobs.Enqueue<QueuedActionJob>(job => job.TryAsync(key, failed, values, culture, roles, userName, tries, 1)));
        return ActionOutcome.Done();
    }
}

/// <summary>The one background job of every queued action (see the head of the file). It is not tried again by itself: the step says how often (<c>tries</c>).</summary>
[AutomaticRetry(Attempts = 0)]
public sealed class QueuedActionJob(ActionExecutor actions, IBackgroundJobClient jobs, ILogger<QueuedActionJob> log)
{
    /// <summary>The form of a job that an earlier version queued.</summary>
    public Task RunAsync(string action, string? failed, Dictionary<string, string?> values, string culture, string[] roles, string? userName) => TryAsync(action, failed, values, culture, roles, userName, 1, 1);

    public async Task TryAsync(string action, string? failed, Dictionary<string, string?> values, string culture, string[] roles, string? userName, int tries, int run)
    {
        var language = System.Globalization.CultureInfo.GetCultureInfo(culture);
        (System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CultureInfo.CurrentUICulture) = (language, language);
        string? reason;
        try
        {
            var result = await actions.RunAsync(action, new ActionInvocation(values, culture, roles, userName));
            if (result.Status == ActionStatus.Ok) return;
            reason = (result.Outcome?.FormError ?? result.Outcome?.FieldErrors?.Values.FirstOrDefault())?.Resolve(language) ?? result.Status.ToString();
            log.LogWarning("The queued action {Action} was refused: {Reason}", action, reason);
        }
        catch (Exception ex) when (failed is not null || run < tries)
        {
            log.LogError(ex, "The queued action {Action} broke in run {Run} of {Tries}.", action, run, tries);
            if (run < tries)
            {
                jobs.Schedule<QueuedActionJob>(job => job.TryAsync(action, failed, values, culture, roles, userName, tries, run + 1), TimeSpan.FromMinutes(5 * run));
                return;
            }
            reason = ex.Message;
        }
        if (failed is not null) await actions.RunAsync(failed, new ActionInvocation(new Dictionary<string, string?>(values, StringComparer.Ordinal) { ["reason"] = reason }, culture, roles, userName));
    }
}
