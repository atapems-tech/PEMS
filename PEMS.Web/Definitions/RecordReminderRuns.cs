using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// When the reminders run: their options, their times and the services that wake them.

/// <summary>Appsettings <c>"RecordReminders": { "Enabled": true, "RunAtLocalTime": "07:00", "Culture": "fa" }</c>: on by default (a model without reminders
/// sends nothing).</summary>
public sealed class RecordReminderOptions
{
    public bool Enabled { get; set; } = true;
    public string RunAtLocalTime { get; set; } = "07:00";
    public string Culture { get; set; } = "fa";

    /// <summary>How often the reminders with <c>at</c> are looked at, in minutes; 0 = never.</summary>
    public int TimedIntervalMinutes { get; set; } = 5;
}

/// <summary>The run of the reminders with a time of their own (<c>at</c>), every <see cref="RecordReminderOptions.TimedIntervalMinutes"/> (never at start-up);
/// the logic is in <see cref="RecordReminders"/>.</summary>
public sealed class RecordTimedReminderBackgroundService(IServiceScopeFactory scopes, IOptions<RecordReminderOptions> options,
    ILogger<RecordTimedReminderBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled || o.TimedIntervalMinutes <= 0) { logger.LogInformation("Timed record reminders are off."); return; }
        var culture = ScheduledRuns.CultureOf(o.Culture);
        await ScheduledRuns.LoopAsync(logger, async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(o.TimedIntervalMinutes), stoppingToken);
            using var scope = scopes.CreateScope();
            if (ScheduledRuns.Paused(scope.ServiceProvider)) return;
            var sent = await RecordReminders.RunAsync(scope.ServiceProvider, Clock.Now, culture, timed: true, _ => true, stoppingToken);
            if (sent > 0) logger.LogInformation("Timed record reminders sent: {Count}.", sent);
        }, stoppingToken);
    }
}

/// <summary>The time of day of a daily run: the text of a setting (HH:mm) and the next moment it comes.</summary>
public static class ReminderSchedule
{
    public static readonly TimeSpan DefaultTime = new(7, 30, 0);

    /// <summary>The time of a setting; a text that is not a time of day gives the default, so a wrong setting never stops the service.</summary>
    public static TimeSpan ParseTime(string? text) => Time(text) ?? DefaultTime;

    /// <summary>A time of day as HH:mm; null for any other text.</summary>
    public static TimeSpan? Time(string? text)
        => TimeSpan.TryParseExact(text?.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromHours(24) ? t
            : null;

    /// <summary>The next run: today when the time is still ahead, else tomorrow.</summary>
    public static DateTime NextRun(DateTime now, TimeSpan timeOfDay)
    {
        var candidate = now.Date + timeOfDay;
        return candidate > now ? candidate : candidate.AddDays(1);
    }
}

/// <summary>The daily run of the record reminders, at the set time (never at start-up); the logic is in <see cref="RecordReminders"/>.</summary>
public sealed class RecordReminderBackgroundService(IServiceScopeFactory scopes, IOptions<RecordReminderOptions> options,
    ILogger<RecordReminderBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled) { logger.LogInformation("Record reminders are off (RecordReminders:Enabled=false)."); return; }
        var time = ReminderSchedule.ParseTime(o.RunAtLocalTime);
        var culture = ScheduledRuns.CultureOf(o.Culture);
        await ScheduledRuns.LoopAsync(logger, async () =>
        {
            var now = Clock.Now;
            var next = (await TimesAsync(time, stoppingToken)).Min(t => ReminderSchedule.NextRun(now, t));
            var wait = next - Clock.Now;
            await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1), stoppingToken);
            using var scope = scopes.CreateScope();
            if (ScheduledRuns.Paused(scope.ServiceProvider)) return;
            var sent = await RecordReminders.RunAsync(scope.ServiceProvider, Clock.Now, culture, timed: false, r => (r.Time ?? time) == next.TimeOfDay,
                stoppingToken);
            logger.LogInformation("Record reminders sent: {Count}.", sent);
        }, stoppingToken);
    }

    private async Task<IReadOnlyList<TimeSpan>> TimesAsync(TimeSpan setting, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            return await RecordReminders.TimesAsync(scope.ServiceProvider, setting, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The times of the record reminders could not be read.");
            return [setting];
        }
    }
}
