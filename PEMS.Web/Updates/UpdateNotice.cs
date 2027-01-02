using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Updates;

/// <summary>Tells every user that PEMS closes, and when.</summary>
public static class UpdateNotice
{
    /// <summary>To save what is open, also when it begins now.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1);

    public static async Task TellAsync(IServiceScopeFactory scopes, DateTime beginsUtc, int minutes, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var all = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().Users.Where(u => u.IsActive).Select(u => u.Id).ToListAsync(ct);
        var title = DefaultTexts.Text("update.notice.title");
        var message = DefaultTexts.Format("update.notice.message", Clock.Local(beginsUtc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), minutes);
        await scope.ServiceProvider.GetRequiredService<INotificationService>()
            .TellAsync(all, own => (title.Resolve(own), message.Resolve(own)), CultureInfo.CurrentUICulture);
    }
}
