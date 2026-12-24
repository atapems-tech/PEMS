using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1082: <c>notification.read</c> (a step): the reader's own unread notifications about one record become read, as when the reader opens the record itself.
/// <c>{ "handler": "notification.read", "parameters": { "relatedType": "Letter" }, "values": { "id": "field:id" } }</c>. It touches only notifications of the signed-in user, so it has no right of its own.
/// SCRUM-1080: <c>relatedType</c> may be a list of kinds; <c>"resolve": true</c> marks the notifications as done instead, those of the user of the employee in the value <c>employee</c> (a step after the
/// work they ask for was written; without the value, those of the signed-in user).
/// </summary>
public sealed class NotificationReadAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "notification.read";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:notification.read");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters?["resolve"] is { } resolve && !(resolve is JsonValue rv && rv.TryGetValue<bool>(out _))) errors.Add(new("/resolve", "wrong-type", "Def_Err_Type", "resolve is true or false."));
        if (Kinds(parameters) is not { Count: > 0 and <= 5 } kinds || kinds.Any(k => k.Length is 0 or > 100)) errors.Add(new("/relatedType", "required", "Def_Err_Required", "relatedType is the kind of record the notifications are about, as the notification effect writes it."));
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of notification.read."));
        return errors;
    }

    /// <summary>The kinds of <c>relatedType</c>: one text, or a list.</summary>
    public static List<string> Kinds(JsonObject? parameters)
        => EntityJson.Str(parameters?["relatedType"]) is { } one ? [one] : parameters?["relatedType"] is JsonArray list ? EntityJson.Names(list).ToList() : [];

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.UserName is not { } userName || Kinds(invocation.Parameters) is not { Count: > 0 } kinds
            || !int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return ActionOutcome.Done();
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var resolve = invocation.Parameters?["resolve"] is JsonValue rv && rv.TryGetValue<bool>(out var yes) && yes;
        var userId = resolve && int.TryParse(invocation.Values.GetValueOrDefault("employee"), NumberStyles.None, CultureInfo.InvariantCulture, out var employee)
            ? await db.Users.Where(u => u.EmployeeId == employee).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct)
            : await db.Users.Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (userId is not { } reader) return ActionOutcome.Done();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();
        foreach (var kind in kinds)
            if (resolve) await notifications.ResolveRelatedAsync(reader, kind, id); else await notifications.MarkRelatedReadAsync(reader, kind, id);
        return ActionOutcome.Done();
    }
}
