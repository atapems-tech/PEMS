using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

public sealed class RemindersRunAction(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey, CatalogInputs.Of("action:reminders.run")), IActionHandler,
    IStepResultKeys
{
    public const string HandlerKey = "reminders.run";
    public const int MaxTypes = 10;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters)
        => ["sent", .. (parameters?["recordTypes"] as JsonObject ?? []).Select(p => p.Key)];

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        var types = Types(parameters);
        if (types.Count is 0 or > MaxTypes
            || types.Any(t => !RecordSql.IsModelKey(t.Model, out _, out _) || t.Name is { } n && (n == "sent" || !RecordSql.IsName(n))))
            errors.Required("/recordTypes", $"recordTypes lists 1 to {MaxTypes} models (module.slug) whose reminders are sent, or names them for the message.");
    }

    private static List<(string? Name, string? Model)> Types(JsonObject? parameters) => parameters?["recordTypes"] switch
    {
        JsonObject named => named.Select(p => ((string?)p.Key, Str(p.Value))).ToList(),
        JsonArray list => list.Select(t => ((string?)null, Str(t))).ToList(),
        _ => [],
    };

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (ValidateParameters(invocation.Parameters).Count > 0) return ActionOutcome.NotSetUp;
        using var scope = scopes.CreateScope();
        var culture = CultureInfo.GetCultureInfo(scope.ServiceProvider.GetService<Microsoft.Extensions.Options.IOptions<RecordReminderOptions>>()?.Value.Culture
            is { Length: > 0 } set ? set : "fa");
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
        var total = 0;
        foreach (var (name, model) in Types(invocation.Parameters))
        {
            var sent = await RecordReminders.RunAsync(scope.ServiceProvider, Clock.Now, culture, timed: false, (type, _) => type.Key == model, ct);
            total += sent;
            if (name is not null) returned[name] = sent.ToString(CultureInfo.InvariantCulture);
        }
        returned["sent"] = total.ToString(CultureInfo.InvariantCulture);
        return ActionOutcome.Done(returned: returned);
    }
}
