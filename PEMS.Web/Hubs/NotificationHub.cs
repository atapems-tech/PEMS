using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace PEMS.Web.Hubs;

/// <summary>Notifications without a refresh. The user comes only from Context.User (the sign-in cookie), never from a parameter, or anybody could join the
/// group of another user. The group is joined in OnConnectedAsync, so it also holds after an automatic reconnect.</summary>
[Authorize]
public class NotificationHub : Hub
{
    public static string GroupFor(int userId) => $"user-{userId}";

    public override async Task OnConnectedAsync()
    {
        await JoinUserGroup();
        await base.OnConnectedAsync();
    }

    // without a parameter, for old clients that call it; the group always comes from the signed-in user
    public async Task JoinUserGroup()
    {
        var value = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(value, out var userId)) return;

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(userId));
    }
}
