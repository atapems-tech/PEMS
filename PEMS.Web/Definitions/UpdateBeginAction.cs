using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.Web.Updates;

namespace PEMS.Web.Definitions;

/// <summary><c>update.begin</c>: plans the update that was tried, for the time <c>at</c> of this server or in a minute, and tells every user. Its definition
/// asks for the security key first.</summary>
public sealed class UpdateBeginAction(ProgramUpdates updates, IServiceScopeFactory scopes) : DefinitionHandler("update.begin"), IActionHandler
{
    private static readonly TimeSpan Notice = TimeSpan.FromMinutes(1);   // to save what is open, also when it begins now

    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var at = TimeOf(invocation.Values.GetValueOrDefault("at"));
        if (at < DateTime.UtcNow) return ActionOutcome.Refused("at", DefaultTexts.Text("update.past"));
        var begins = at ?? DateTime.UtcNow + Notice;
        if (!updates.Plan(begins, invocation.UserName)) return ActionOutcome.Refused(DefaultTexts.Text("update.notTried"));
        await TellAsync(Clock.Local(begins), ct);
        return ActionOutcome.Done();
    }

    private static DateTime? TimeOf(string? typed)
        => DateTime.TryParse(typed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

    private async Task TellAsync(DateTime local, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var all = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().Users.Where(u => u.IsActive).Select(u => u.Id).ToListAsync(ct);
        var title = DefaultTexts.Text("update.notice.title");
        var message = DefaultTexts.Format("update.notice.message", local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        await scope.ServiceProvider.GetRequiredService<INotificationService>()
            .TellAsync(all, own => (title.Resolve(own), message.Resolve(own)), CultureInfo.CurrentUICulture);
    }
}
