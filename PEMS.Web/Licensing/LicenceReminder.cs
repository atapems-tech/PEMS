using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Licensing.Evaluation;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Licensing;

/// <summary>Tells every system administrator, in their language, that the licence ends: 30, 14 and 7 days before and on the last day, each once
/// (SCRUM-135). The message leads to the licence page.</summary>
public sealed class LicenceReminder(PEMSDbContext db, UserManager<ApplicationUser> users, INotificationService notifications)
{
    public const string RelatedType = "LicenceEnds";

    private static readonly int[] Days = [1, 7, 14, 30];

    /// <summary>The reminder that belongs to this many days left; null while the end is further away, and after it.</summary>
    public static int? DueAt(int? daysLeft) => daysLeft > 0 && Days.Any(d => daysLeft <= d) ? Days.First(d => daysLeft <= d) : null;

    public async Task TellAsync(LicenseStatus status, CancellationToken ct = default)
    {
        if (DueAt(status.DaysLeft) is not { } due || status.ExpiresUtc is not { } ends) return;
        var id = (int)(ends - DateTimeOffset.UnixEpoch).TotalDays * 100 + due;   // a renewed licence has reminders of its own
        if (await db.Notifications.AnyAsync(n => n.RelatedType == RelatedType && n.RelatedId == id, ct)) return;
        var admins = (await users.GetUsersInRoleAsync(SystemRoles.SystemAdmin)).Where(a => a.IsActive).Select(a => a.Id).Distinct().ToList();
        var message = DefaultTexts.Format("licence.ends.message", status.DaysLeft);
        await notifications.TellAsync(admins, own => (DefaultTexts.Text("licence.ends.title").Resolve(own), message.Resolve(own)),
            CultureInfo.CurrentUICulture, LicenseGateMiddleware.LicencePage, RelatedType, id);
    }
}
