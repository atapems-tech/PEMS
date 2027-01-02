using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Licensing.Evaluation;
using PEMS.Persistence.Services;
using PEMS.Tests.Security;
using PEMS.Web.Licensing;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-135: the administrators are told that the licence ends, each reminder once.</summary>
public class LicenceReminderTests
{
    private sealed class NoLiveMessages : INotificationBroadcaster
    {
        public Task BroadcastNotificationAsync(int userId, NotificationDto notification, int unreadCount) => Task.CompletedTask;
        public Task BroadcastUnreadCountAsync(int userId, int unreadCount) => Task.CompletedTask;
    }

    [Theory]
    [InlineData(31, null)] [InlineData(30, 30)] [InlineData(15, 30)] [InlineData(14, 14)] [InlineData(7, 7)] [InlineData(2, 7)] [InlineData(1, 1)]
    [InlineData(0, null)] [InlineData(null, null)]
    public void Reminders_are_due_30_14_and_7_days_and_1_day_before_the_end(int? daysLeft, int? due) => Assert.Equal(due, LicenceReminder.DueAt(daysLeft));

    [Fact]
    public async Task Every_active_administrator_is_told_once_and_again_at_the_next_reminder()
    {
        var world = RecoveryTestWorld.Create("licence-ends");
        var admin = await world.AddUser("admin", admin: true);
        await world.AddUser("away", admin: true, active: false);
        await world.AddUser("worker", admin: false);
        var reminder = new LicenceReminder(world.Ctx, world.Users, new NotificationService(world.Ctx, new NoLiveMessages()));
        var status = LicenseStatus.NotEnforced with { State = LicenseState.ActiveWarning, ExpiresUtc = world.Clock.Now.AddDays(14), DaysLeft = 14 };

        await reminder.TellAsync(status);
        await reminder.TellAsync(status with { DaysLeft = 12 });
        var told = Assert.Single(world.Ctx.Notifications);
        Assert.Equal((admin.Id, LicenseGateMiddleware.LicencePage), (told.UserId, told.LinkUrl));

        await reminder.TellAsync(status with { DaysLeft = 7 });
        Assert.Equal(2, world.Ctx.Notifications.Count());
    }
}
