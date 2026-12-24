using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1080: action.run (a step): runs another action of the store with the values of the step, so the steps two buttons share are written once (save the letter; save it and send it).
//   { "as": "saved", "handler": "action.run", "parameters": { "action": "letter-compose-store" }, "values": { "reason": "literal:Draft" } }
// The other action is asked for its own right (its permission and the gates of its steps), runs in the transaction of the calling action, and its refusal is the refusal of the whole. The step returns
// what the other action returned (step:saved.done.id). Its success text, redirect and confirmation by a security key are not used; an action that asks for such a confirmation is refused. An action
// that is run this way runs no third one.
// "askWhenRun": true (SCRUM-1374) is for a step with a when, one of several ways an action can go: the right to the other action is asked when the step runs, not before, so a user without it
// can still go the other ways.

public sealed class ActionRunStep(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "action.run", AskWhenRun = "askWhenRun";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:action.run");
    private static readonly AsyncLocal<bool> Inside = new();
    private static readonly TranslatableText NotSetUp = TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است."));

    /// <summary>SCRUM-1374: an action judged from here on is not run by this step but starts on its own (action.queue); it holds for the calling async method only.</summary>
    internal static void StartFresh() => Inside.Value = false;

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of action.run."));
        if (EntityJson.Str(parameters?["action"]) is not { } key || !System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z0-9][a-z0-9._-]{0,80}$")) errors.Add(new("/action", "required", "Def_Err_Required", "action is the key of the action to run."));
        if (parameters?[AskWhenRun] is { } late && !(late is JsonValue value && value.TryGetValue<bool>(out _))) errors.Add(new("/" + AskWhenRun, "wrong-type", "Def_Err_Type", "askWhenRun is true or false."));
        return errors;
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters?[AskWhenRun] is JsonValue late && late.TryGetValue<bool>(out var asksLater) && asksLater) return true;
        if (Inside.Value || EntityJson.Str(invocation.Parameters?["action"]) is not { } key) return false;
        using var scope = ActionScope.Open(scopes);
        Inside.Value = true;
        try { return await scope.ServiceProvider.GetRequiredService<ActionExecutor>().AccessAsync(key, invocation, ct: ct) == ActionAccess.Allowed; }
        finally { Inside.Value = false; }
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Inside.Value || ValidateParameters(invocation.Parameters).Count > 0) return ActionOutcome.Refused(NotSetUp);
        using var scope = ActionScope.Open(scopes);
        var actions = scope.ServiceProvider.GetRequiredService<ActionExecutor>();
        var key = EntityJson.Str(invocation.Parameters!["action"])!;
        if ((await actions.ResolveAsync(key, ct: ct))?["stepUp"] is not null) return ActionOutcome.Refused(NotSetUp);
        Inside.Value = true;
        try
        {
            var result = await actions.RunAsync(key, invocation, ct: ct);
            return result.Status switch
            {
                ActionStatus.Ok => ActionOutcome.Done(null, null, result.Outcome?.Returned),
                ActionStatus.Forbidden => ActionOutcome.Refused(TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید."))),
                _ => result.Outcome is { Ok: false } refused ? refused : ActionOutcome.Refused(NotSetUp),
            };
        }
        finally { Inside.Value = false; }
    }
}
