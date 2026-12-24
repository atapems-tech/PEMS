using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1087: the notifications of the signed-in user as a data source and as an action. Whose they are is always the user of the request, never a value of the request.
//   { "kind": "grid", "provider": "notifications" }                                 rows: notificationId, title, message, createdDate (sortable text), created (a date as the reader reads
//                                                                                   it), status (Unread, Read, Dismissed), isRead, isUnread; the filter "filter" is all, unread, read or dismissed
//   { "kind": "grid", "provider": "notifications", "parameters": { "count": true } }  one row { unread }: how many active ones are not read
//   { "kind": "handler", "handler": "notification.mark", "parameters": { "mark": "read" | "dismissed", "all": true } }   without all: the one whose id was posted
public sealed class NotificationsProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public const string ProviderKey = "notifications", Filter = "filter";
    public const int PageSize = 100, MaxPages = 10;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:notifications");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = Properties.Unknown(parameters ?? []).Select(name => new DefinitionFieldError("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of notifications.")).ToList();
        if (parameters?["count"] is { } count && !(count is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new("/count", "wrong-type", "Def_Err_Type", "count is true or false."));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var service = scope.ServiceProvider.GetRequiredService<INotificationService>();
        var user = SignedInUser.From(scope.ServiceProvider, request.UserName).Id;
        if (string.Equals(request.Parameters.GetValueOrDefault("count"), "true", StringComparison.OrdinalIgnoreCase))
            return ([new Dictionary<string, object?>(StringComparer.Ordinal) { ["unread"] = user is { } counted ? await service.GetUnreadCountAsync(counted) : 0 }], 1);
        if (user is not { } reader) return ([], 0);
        var filter = request.Grid.Filters.FirstOrDefault(f => f.Field == Filter)?.Value;
        var rows = new List<Dictionary<string, object?>>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var read = await service.GetInboxAsync(reader, string.IsNullOrWhiteSpace(filter) ? "all" : filter, page, PageSize);
            rows.AddRange(read.Items.Select(Row));
            if (read.Items.Count == 0 || rows.Count >= read.TotalCount) break;
        }
        return GridRows.Page(rows, request.Grid, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Filter });
    }

    /// <summary>One notification as a row. Pure.</summary>
    public static Dictionary<string, object?> Row(NotificationDto n) => new(StringComparer.Ordinal)
    {
        ["notificationId"] = n.NotificationId,
        ["title"] = n.Title,
        ["message"] = n.Message,
        ["createdDate"] = n.CreatedDate.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        ["created"] = PEMS.UI.PemsDates.DateTime(n.CreatedDate),
        ["status"] = n.DismissedDate.HasValue ? "Dismissed" : n.IsRead ? "Read" : "Unread",
        ["isRead"] = n.IsRead,
        ["isUnread"] = !n.IsRead && !n.DismissedDate.HasValue,
    };
}

/// <summary>Marks one notification of the signed-in user, or all of them, as read or dismissed (see the head of the file). The bell of the user's open pages is told by the service.</summary>
public sealed class NotificationMarkAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "notification.mark";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:notification.mark");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = Properties.Unknown(parameters ?? []).Select(name => new DefinitionFieldError("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of notification.mark.")).ToList();
        if (EntityJson.Str(parameters?["mark"]) is not ("read" or "dismissed")) errors.Add(new("/mark", "required", "Def_Err_Required", "mark is read or dismissed."));
        if (parameters?["all"] is { } all && !(all is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new("/all", "wrong-type", "Def_Err_Type", "all is true or false."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var service = scope.ServiceProvider.GetRequiredService<INotificationService>();
        var dismiss = EntityJson.Str(invocation.Parameters?["mark"]) == "dismissed";
        var all = invocation.Parameters?["all"] is JsonValue v && v.TryGetValue<bool>(out var every) && every;
        var missing = ActionOutcome.Refused(TranslatableText.Of(("en", "Notification not found."), ("fa", "اعلان پیدا نشد.")));
        if (SignedInUser.From(scope.ServiceProvider, invocation.UserName).Id is not { } user) return missing;
        if (all) { await (dismiss ? service.DismissAllAsync(user) : service.MarkAllAsReadAsync(user)); return ActionOutcome.Done(); }
        if (!int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return missing;
        return await (dismiss ? service.DismissAsync(user, id) : service.MarkAsReadAsync(user, id)) ? ActionOutcome.Done() : missing;
    }
}

/// <summary>The page a notification of the signed-in user leads to; opening it marks it read. Someone else's is not found.</summary>
public sealed class NotificationLinkTarget : ILinkTarget
{
    public string Key => "notification";

    public async Task<string?> PathAsync(IServiceProvider services, int id, DataSourceRequest request, CancellationToken ct)
        => SignedInUser.From(services, request.UserName).Id is { } user ? await services.GetRequiredService<INotificationService>().OpenAsync(user, id) : null;
}
