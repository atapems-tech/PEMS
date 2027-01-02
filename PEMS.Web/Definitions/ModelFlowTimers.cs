using System.Globalization;
using Microsoft.Extensions.Options;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The timers of the model flows.</summary>
public static class ModelFlowTimers
{
    /// <summary>The user name the history and the effects of a step a timer takes are written as.</summary>
    public const string SystemUser = "system:flow-timer";

    /// <summary>One run over every model whose flow has timers; the number of steps taken.</summary>
    public static async Task<int> RunAsync(IServiceProvider services, DateTime now, CancellationToken ct)
    {
        var acted = 0;
        foreach (var (type, flow) in await FlowPlace.AllAsync(services, ct))
        {
            for (var i = 0; i < flow.Timers.Count; i++)
            {
                var timer = flow.Timers[i];
                try { acted += await RowsAsync(services, type, timer, now, ct); }
                // its table is not made yet
                catch (Exception ex) when (!ct.IsCancellationRequested) { ScheduledRuns.Logger(services)?.LogWarning(ex,
                    "The rows of timer {Timer} of {Model} could not be read.", i, type.Key); }
            }
        }
        return acted;
    }

    private static Task<int> StepAsync(IServiceProvider services, RecordModel type, IEnumerable<int> records, string step, CancellationToken ct)
        => ScheduledRuns.EachAsync(services, $"flow-timer:{type.Key}:{step}", records,
            async id => (await ModelFlows.TakeAsSystemAsync(services, type, id, step, ct)).Ok ? 1 : 0, ct);

    /// <summary>Now minus the age the timer's setting names; null when the setting is missing or below 1.</summary>
    public static DateTime? Cutoff(FlowTimer timer, string? setting, DateTime now)
        => !int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var age) || age is < 1 or > 10000 ? null
            : timer.AgeUnit switch { "years" => now.AddYears(-Math.Min(age, 1000)), "months" => now.AddMonths(-age), _ => now.AddDays(-age) };

    private static async Task<int> RowsAsync(IServiceProvider services, RecordModel type, FlowTimer timer, DateTime now, CancellationToken ct)
    {
        if (Cutoff(timer, timer.AgeSetting is { } key ? services.GetService<IConfiguration>()?[key] : null, now) is not { } cutoff) return 0;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Add(RecordSql.Column(type, "is-active") + " = 1");
        await filter.WhereAsync(services, timer.Where, name => name == "cutoff" ? cutoff.ToString("s", CultureInfo.InvariantCulture) : null, null, ct);
        var id = RecordSql.Column(type, "id");
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
            $"SELECT {id} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {id};", parameters, ["id"], ct);
        return await StepAsync(services, type, rows.Select(r => RecordLookups.Id(r["id"])).OfType<int>(), timer.Transition, ct);
    }
}

/// <summary>Appsettings <c>"ModelFlowTimers": { "Enabled": true, "EveryMinutes": 60 }</c>: on by default (a flow without timers does nothing).</summary>
public sealed class ModelFlowTimerOptions
{
    public bool Enabled { get; set; } = true;
    public int EveryMinutes { get; set; } = 60;
}

/// <summary>The run of the flow timers, every <see cref="ModelFlowTimerOptions.EveryMinutes"/> (never at start-up); the logic is in
/// <see cref="ModelFlowTimers"/>.</summary>
public sealed class ModelFlowTimerBackgroundService(IServiceScopeFactory scopes, IOptions<ModelFlowTimerOptions> options,
    ILogger<ModelFlowTimerBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled) { logger.LogInformation("Flow timers are off (ModelFlowTimers:Enabled=false)."); return; }
        var every = TimeSpan.FromMinutes(Math.Clamp(o.EveryMinutes, 5, 1440));
        await ScheduledRuns.LoopAsync(logger, async () =>
        {
            await Task.Delay(every, stoppingToken);
            using var scope = scopes.CreateScope();
            if (ScheduledRuns.Paused(scope.ServiceProvider)) return;
            var acted = await ModelFlowTimers.RunAsync(scope.ServiceProvider, Clock.Now, stoppingToken);
            logger.LogInformation("Flow timers acted: {Count}.", acted);
        }, stoppingToken);
    }
}
