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

    /// <summary>Every record that is in the status since a moment before <c>@p3</c>.</summary>
    public const string DueInStatusSelect = """
        SELECT [record], MIN([entered-at]) AS [entered-at] FROM [admin].[workflow-task]
        WHERE [module] = @p0 AND [model] = @p1 AND [status] = @p2 AND [closed-at] IS NULL GROUP BY [record] HAVING MIN([entered-at]) <= @p3 ORDER BY [record];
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
        => $"{RelatedPrefix(type, timer)}{entered.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}:{window.ToString(CultureInfo.InvariantCulture)}";

    private static string RelatedPrefix(RecordType type, int timer) => $"flow-timer:{type.Key}:{timer.ToString(CultureInfo.InvariantCulture)}:";

    /// <summary>One run over every model whose flow has timers; the number of notifications sent and steps taken.</summary>
    public static async Task<int> RunAsync(IServiceProvider services, DateTime utcNow, CultureInfo culture, CancellationToken ct)
    {
        var acted = 0;
        foreach (var type in await services.GetRequiredService<RecordTypeRegistry>().ModelsAsync(ct))
        {
            if (await ModelFlows.ForAsync(services, type, ct) is not { Timers.Count: > 0 } flow) continue;
            for (var i = 0; i < flow.Timers.Count; i++)
            {
                var timer = flow.Timers[i];
                try { acted += timer.Where is null ? await StatusAsync(services, type, timer, i, utcNow, culture, ct) : await RowsAsync(services, type, timer, DateTime.Now, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { ScheduledRuns.Logger(services)?.LogWarning(ex, "The rows of timer {Timer} of {Model} could not be read.", i, type.Key); }   // its table is not made yet
            }
        }
        return acted;
    }

    /// <summary>A timer of a status: every record that is in it for long enough takes the step, or its roles are told once per window.</summary>
    private static async Task<int> StatusAsync(IServiceProvider services, RecordType type, FlowTimer timer, int index, DateTime utcNow, CultureInfo culture, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var due = new Dictionary<int, string>();   // in the order of the records; with the related type of the window
        foreach (var row in await RecordDb.RowsAsync(db, DueInStatusSelect, [module, model, timer.Status, utcNow.AddHours(-timer.AfterHours)], ["record", "entered-at"], ct))
            if (ModelFlowActors.Employee(row["record"]) is { } id && row["entered-at"] is DateTime entered && Window(timer, entered, utcNow) is { } window)
                due[id] = RelatedType(type, index, entered, window);
        if (timer.Transition is { } step) return await StepAsync(services, type, due.Keys, step, ct);
        if (due.Count == 0) return 0;

        var users = (await RecordNotify.InRolesAsync(db, timer.Roles, ct)).Select(u => u.Id).ToList();
        var prefix = RelatedPrefix(type, index);
        var fa = culture.TwoLetterISOLanguageName == "fa";
        var title = fa ? $"زمان مرحله‌ی «{timer.Status}» گذشته است" : $"The time of the step '{timer.Status}' has passed";
        var text = timer.Text is { } own ? KindChecks.Str(own[fa ? "fa" : "en"]) ?? KindChecks.Str(own[fa ? "en" : "fa"]) : null;
        var notifications = services.GetRequiredService<INotificationService>();
        var sent = 0;
        foreach (var some in due.Keys.Chunk(ScheduledRuns.Batch))
        {
            var ids = some.ToList();
            var told = (await db.Notifications.AsNoTracking().Where(n => n.RelatedId != null && ids.Contains(n.RelatedId.Value) && n.RelatedType!.StartsWith(prefix))
                .Select(n => new { n.RelatedId, n.RelatedType }).Distinct().ToListAsync(ct)).Select(n => (n.RelatedId!.Value, n.RelatedType)).ToHashSet();
            sent += await ScheduledRuns.EachAsync(services, prefix, ids.Where(id => !told.Contains((id, due[id]))), async id =>
            {
                var message = text ?? (fa ? $"رکورد {id} از {type.Key} بیش از {timer.AfterHours} ساعت در مرحله‌ی «{timer.Status}» مانده است."
                    : $"{type.Key} record {id} has been in '{timer.Status}' for more than {timer.AfterHours} hours.");
                await notifications.CreateManyAsync(users, title, message, $"/{module}/{model}/{id.ToString(CultureInfo.InvariantCulture)}", due[id], id);
                return users.Count;
            }, ct);
        }
        return sent;
    }

    /// <summary>Takes the step on each record as the system; the number of steps taken (a record the step does not leave is passed by).</summary>
    private static Task<int> StepAsync(IServiceProvider services, RecordType type, IEnumerable<int> records, string step, CancellationToken ct)
        => ScheduledRuns.EachAsync(services, $"flow-timer:{type.Key}:{step}", records, async id => (await ModelFlows.TakeAsSystemAsync(services, type, id, step, ct)).Ok ? 1 : 0, ct);

    /// <summary>SCRUM-1080: now minus the age the timer's setting names; null when the setting is missing or below 1.</summary>
    public static DateTime? Cutoff(FlowTimer timer, string? setting, DateTime now)
        => !int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var age) || age is < 1 or > 10000 ? null
            : timer.AgeUnit switch { "years" => now.AddYears(-Math.Min(age, 1000)), "months" => now.AddMonths(-age), _ => now.AddDays(-age) };

    /// <summary>SCRUM-1080: a timer of its own <c>where</c> takes its step on every row the where keeps.</summary>
    private static async Task<int> RowsAsync(IServiceProvider services, RecordType type, FlowTimer timer, DateTime now, CancellationToken ct)
    {
        if (Cutoff(timer, timer.AgeSetting is { } key ? services.GetService<IConfiguration>()?[key] : null, now) is not { } cutoff) return 0;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, timer.Where, name => name == "cutoff" ? cutoff.ToString("s", CultureInfo.InvariantCulture) : null, ct), null);
        var id = RecordSql.Sys(type, "id");
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), $"SELECT {id} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {id};", parameters, ["id"], ct);
        return await StepAsync(services, type, rows.Select(r => RecordLookups.Id(r["id"])).OfType<int>(), timer.Transition!, ct);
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
        var culture = ScheduledRuns.CultureOf(o.Culture);
        var every = TimeSpan.FromMinutes(Math.Clamp(o.EveryMinutes, 5, 1440));
        await ScheduledRuns.LoopAsync(logger, async () =>
        {
            await Task.Delay(every, stoppingToken);
            using var scope = scopes.CreateScope();
            var acted = await ModelFlowTimers.RunAsync(scope.ServiceProvider, DateTime.UtcNow, culture, stoppingToken);
            logger.LogInformation("Flow timers acted: {Count}.", acted);
        }, stoppingToken);
    }
}
