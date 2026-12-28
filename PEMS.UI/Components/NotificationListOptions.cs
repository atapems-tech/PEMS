using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// SCRUM-841: the list of the bell dropdown. The component writes the header, the list element and the footer; pems-notification-list.js reads the items
// (GET {Source}, a list of
// { notificationId, title, message, created, isRead, openUrl }) and fills the list from the notif-item templates. The mark-all and dismiss buttons are the
// ones notifications-hub.js already serves (data-notif-action).

/// <summary>The texts of the notification list (inputs, ADR-0008).</summary>
public sealed record NotificationListTexts
{
    public TranslatableText Title { get; init; } = DefaultTexts.Text("ui.notificationList.title");
    public TranslatableText MarkAll { get; init; } = DefaultTexts.Text("ui.notificationList.markAll");
    public TranslatableText Dismiss { get; init; } = DefaultTexts.Text("ui.notificationList.dismiss");
    public TranslatableText NoNew { get; init; } = DefaultTexts.Text("ui.notificationList.noNew");
    public TranslatableText ViewAll { get; init; } = DefaultTexts.Text("ui.notificationList.viewAll");
    public TranslatableText Loading { get; init; } = DefaultTexts.Text("ui.notificationList.loading");
    public TranslatableText Error { get; init; } = DefaultTexts.Text("ui.notificationList.error");
}

/// <summary>Inputs of <see cref="PemsNotificationList"/>.</summary>
public sealed record NotificationListOptions : FrameOptions
{
    public string Source { get; init; } = "/x/notification-dropdown";
    public string ViewAllUrl { get; init; } = "/p/notifications";
    public NotificationListTexts Texts { get; init; } = new();
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}
