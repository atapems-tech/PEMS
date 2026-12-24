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
        if (EntityJson.Str(parameters?["relatedType"]) is not { Length: > 0 and <= 100 }) errors.Add(new("/relatedType", "required", "Def_Err_Required", "relatedType is the kind of record the notifications are about, as the notification effect writes it."));
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of notification.read."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.UserName is not { } userName || EntityJson.Str(invocation.Parameters?["relatedType"]) is not { } kind
            || !int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return ActionOutcome.Done();
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var userId = await db.Users.Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (userId is { } reader) await scope.ServiceProvider.GetRequiredService<INotificationService>().MarkRelatedReadAsync(reader, kind, id);
        return ActionOutcome.Done();
    }
}
