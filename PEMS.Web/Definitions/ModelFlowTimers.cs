using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B12 of SCRUM-1250): the timers of the model flows. A record is in a status since the earliest <c>entered-at</c> of its open <c>[admin].[workflow-task]</c> rows for it
/// (as B3 reads it); a timer is due <c>afterHours</c> later and again every <c>repeatHours</c>. A due timer notifies its roles once per window (de-duplicated by the notification's related
/// type, as the record reminders are) or takes its transition as the system. A record that left the status has no open task there, so its timers stop.
/// <para>SCRUM-1080: a timer with a <c>where</c> does not look at a status: <c>{ "where": { "letter-date": { "lt": "param:cutoff" } }, "age": { "setting": "Letters:ArchiveAfterYears", "unit": "years" },
/// "transition": "archive" }</c> takes the transition, as the system, on the rows of the where. <c>param:cutoff</c> is now minus the age; a setting that is missing or below 1 turns the timer off.</para>
/// </summary>
public static class ModelFlowTimers
{
    /// <summary>The user name the history and the effects of a step a timer takes are written as.</summary>
    public const string SystemUser = "system:flow-timer";

    /// <summary>The most records one timer acts on in one run.</summary>
    public const int MaxRecordsPerTimer = 500;

    public const string OpenInStatusSelect = """
        SELECT TOP (500) [record], MIN([entered-at]) AS [entered-at] FROM [admin].[workflow-task]
        WHERE [module] = @p0 AND [model] = @p1 AND [status] = @p2 AND [closed-at] IS NULL GROUP BY [record] ORDER BY [record];
        """;

    /// <summary>
    /// The window of <paramref name="timer"/> at <paramref name="now"/> for a record in its status since <paramref name="entered"/>: null when it is not due (or the record is not in the status),
    /// 0 from <c>afterHours</c> on, and 1, 2, ... for each <c>repeatHours</c> after that (a timer without repeat stays in window 0).
    /// </summary>
    public static int? Window(FlowTimer timer, DateTime? entered, DateTime now)
    {
        if (entered is not { } since || now < since.AddHours(timer.AfterHours)) return null;
        if (timer.RepeatHours is not { } repeat) return 0;
        return (int)((now - since.AddHours(timer.AfterHours)).TotalHours / repeat);
    }

    /// <summary>The related type of a timer's notifications of one stay in the status and one window: one per person, record and window.</summary>
    public static string RelatedType(RecordType type, int timer, DateTime entered, int window)
        => $"flow-timer:{type.Key}:{timer.ToString(CultureInfo.InvariantCulture)}:{entered.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}:{window.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>One run over every model whose flow has timers; the number of notifications sent and steps taken.</summary>
    public static async Task<int> RunAsync(IServiceProvider services, DateTime utcNow, CultureInfo culture, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var acted = 0;
        foreach (var type in await services.GetRequiredService<RecordTypeRegistry>().ModelsAsync(ct))
        {
            if (await ModelFlows.ForAsync(services, type, ct) is not { Timers.Count: > 0 } flow) continue;
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            for (var i = 0; i < flow.Timers.Count; i++)
            {
                var timer = flow.Timers[i];
                if (timer.Where is not null) { acted += await RowsAsync(services, db, type, timer, DateTime.Now, ct); continue; }
                List<Dictionary<string, object?>> open;
                try { open = await RecordDb.RowsAsync(db, OpenInStatusSelect, [module, model, timer.Status], ["record", "entered-at"], ct); }
                catch (DbException) { continue; }   // the task table is not made yet
                foreach (var row in open)
                {
                    if (ModelFlowActors.Employee(row.GetValueOrDefault("record")) is not { } id || row.GetValueOrDefault("entered-at") is not DateTime entered
                        || Window(timer, entered, utcNow) is not { } window)
                        continue;
                    if (timer.Transition is { } step)
                    {
                        if ((await ModelFlows.TakeAsSystemAsync(services, type, id, step, ct)).Ok) acted++;
                        continue;
                    }
                    acted += await NotifyAsync(services, db, type, module, model, id, timer, RelatedType(type, i, entered, window), culture, ct);
                }
            }
        }
        return acted;
    }

    /// <summary>SCRUM-1080: now minus the age the timer's setting names; null when the setting is missing or below 1.</summary>
    public static DateTime? Cutoff(FlowTimer timer, string? setting, DateTime now)
        => !int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var age) || age is < 1 or > 10000 ? null
            : timer.AgeUnit switch { "years" => now.AddYears(-Math.Min(age, 1000)), "months" => now.AddMonths(-age), _ => now.AddDays(-age) };

    private static async Task<int> RowsAsync(IServiceProvider services, PEMSDbContext db, RecordType type, FlowTimer timer, DateTime now, CancellationToken ct)
    {
        if (Cutoff(timer, timer.AgeSetting is { } key ? services.GetService<IConfiguration>()?[key] : null, now) is not { } cutoff) return 0;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, timer.Where, name => name == "cutoff" ? cutoff.ToString("s", CultureInfo.InvariantCulture) : null, ct), null);
        var id = RecordSql.Sys(type, "id");
        List<Dictionary<string, object?>> rows;
        try { rows = await RecordDb.RowsAsync(db, $"SELECT TOP ({MaxRecordsPerTimer}) {id} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {id};", parameters, ["id"], ct); }
        catch (DbException) { return 0; }   // the table is not made yet
        var acted = 0;
        foreach (var row in rows)
            if (RecordLookups.Id(row["id"]) is { } record && (await ModelFlows.TakeAsSystemAsync(services, type, record, timer.Transition!, ct)).Ok) acted++;
        return acted;
    }

    private static async Task<int> NotifyAsync(IServiceProvider services, PEMSDbContext db, RecordType type, string module, string model, int id, FlowTimer timer, string related,
        CultureInfo culture, CancellationToken ct)
    {
        if (await db.Notifications.AsNoTracking().AnyAsync(n => n.RelatedType == related && n.RelatedId == id, ct)) return 0;   // this window is told already
        var roleNames = timer.Roles.ToList();
        var users = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           join u in db.Users on ur.UserId equals u.Id
                           where roleNames.Contains(r.Name!) && u.IsActive
                           select ur.UserId).Distinct().Take(ModelFlows.MaxNotified).ToListAsync(ct);
        var fa = culture.TwoLetterISOLanguageName == "fa";
        var title = fa ? $"زمان مرحله‌ی «{timer.Status}» گذشته است" : $"The time of the step '{timer.Status}' has passed";
        var message = (timer.Text is { } text ? KindChecks.Str(text[fa ? "fa" : "en"]) ?? KindChecks.Str(text[fa ? "en" : "fa"]) : null)
            ?? (fa ? $"رکورد {id} از {type.Key} بیش از {timer.AfterHours} ساعت در مرحله‌ی «{timer.Status}» مانده است." : $"{type.Key} record {id} has been in '{timer.Status}' for more than {timer.AfterHours} hours.");
        var notifications = services.GetRequiredService<INotificationService>();
        foreach (var user in users)
            await notifications.CreateAsync(user, title, message, $"/{module}/{model}/{id.ToString(CultureInfo.InvariantCulture)}", related, id);
        return users.Count;
    }
}

/// <summary>appsettings <c>"ModelFlowTimers": { "Enabled": true, "EveryMinutes": 60, "Culture": "fa" }</c>: on by default (a flow without timers does nothing).</summary>
public sealed class ModelFlowTimerOptions
{
    public bool Enabled { get; set; } = true;
    public int EveryMinutes { get; set; } = 60;
    public string Culture { get; set; } = "fa";
}

/// <summary>SCRUM-1304 (E1-B12): the run of the flow timers, every <see cref="ModelFlowTimerOptions.EveryMinutes"/> (never at start-up); the logic is in <see cref="ModelFlowTimers"/>.</summary>
public sealed class ModelFlowTimerBackgroundService(IServiceScopeFactory scopes, IOptions<ModelFlowTimerOptions> options, ILogger<ModelFlowTimerBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled) { logger.LogInformation("Flow timers are off (ModelFlowTimers:Enabled=false)."); return; }
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo(o.Culture); } catch (CultureNotFoundException) { culture = CultureInfo.GetCultureInfo("fa"); }
        var every = TimeSpan.FromMinutes(Math.Clamp(o.EveryMinutes, 5, 1440));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(every, stoppingToken);
                using var scope = scopes.CreateScope();
                var acted = await ModelFlowTimers.RunAsync(scope.ServiceProvider, DateTime.UtcNow, culture, stoppingToken);
                logger.LogInformation("Flow timers acted: {Count}.", acted);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { logger.LogError(ex, "Flow timer run failed."); }
        }
    }
}
