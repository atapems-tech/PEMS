using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1080 (Robust Flexible DEC, engine extend): reminders.run, a button that sends the reminders of the named models now, without waiting for the daily run:
//   { "handler": "reminders.run", "parameters": { "recordTypes": ["shop.order", "shop.order-line"] } }
// Every reminder of these models without a time of its own is run, also one with "daily": false. A reminder sent twice on one day takes the place of the earlier one (RecordReminders). It
// returns sent, the number of notifications. The action's own permission or roles say who may press it: the texts are the system's, to the people the records name.

public sealed class RemindersRunAction(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "reminders.run";
    public const int MaxTypes = 10;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:reminders.run");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["sent"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of reminders.run."));
        if (parameters?["recordTypes"] is not JsonArray { Count: >= 1 and <= MaxTypes } types || types.Any(t => !RecordSql.IsModelKey(EntityJson.Str(t), out _, out _)))
            errors.Add(new("/recordTypes", "required", "Def_Err_Required", $"recordTypes lists 1 to {MaxTypes} models (module.slug) whose reminders are sent."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (ValidateParameters(invocation.Parameters).Count > 0) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        var types = EntityJson.Names(invocation.Parameters!["recordTypes"]).ToHashSet(StringComparer.Ordinal);
        using var scope = scopes.CreateScope();
        var culture = CultureInfo.GetCultureInfo(scope.ServiceProvider.GetService<Microsoft.Extensions.Options.IOptions<RecordReminderOptions>>()?.Value.Culture is { Length: > 0 } set ? set : "fa");
        var sent = await RecordReminders.RunAsync(scope.ServiceProvider, DateTime.Now, culture, timed: false, (type, _) => types.Contains(type.Key), ct);
        return ActionOutcome.Done(returned: new Dictionary<string, string?>(StringComparer.Ordinal) { ["sent"] = sent.ToString(CultureInfo.InvariantCulture) });
    }
}
