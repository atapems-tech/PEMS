using System.Globalization;
using PEMS.Persistence.Context;
using PEMS.Web.Licensing;

namespace PEMS.Web.Definitions;

/// <summary>What the runs without a user share (<see cref="ModelFlowTimers"/>, <see cref="RecordReminders"/>): a run reaches every row it finds, and neither a
/// failing row nor a failing run stops the next.</summary>
internal static class ScheduledRuns
{
    /// <summary>The rows read at a time.</summary>
    public const int Batch = 500;

    /// <summary>The culture of a setting; Persian for a name that is none.</summary>
    public static CultureInfo CultureOf(string name)
    {
        try { return CultureInfo.GetCultureInfo(name); } catch (CultureNotFoundException) { return CultureInfo.GetCultureInfo("fa"); }
    }

    /// <summary>The licence allows no changes now: a run is left out, and the next one comes at its own time.</summary>
    public static bool Paused(IServiceProvider services) => services.GetService<LicenseStateHolder>()?.Current.WritesAllowed == false;

    /// <summary>Repeats <paramref name="run"/> (which waits for its own time) until the application stops.</summary>
    public static async Task LoopAsync(ILogger logger, Func<Task> run, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await run(); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "The scheduled run failed."); }
        }
    }

    /// <summary>Does <paramref name="work"/> for each record once; one that fails is logged and the next ones go on.</summary>
    public static async Task<int> EachAsync(IServiceProvider services, string what, IEnumerable<int> records, Func<int, Task<int>> work, CancellationToken ct)
    {
        var count = 0;
        foreach (var id in records)
        {
            ct.ThrowIfCancellationRequested();
            try { count += await work(id); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Logger(services)?.LogError(ex, "{What}: record {Id} failed; the run goes on.", what, id);
                services.GetRequiredService<PEMSDbContext>().ChangeTracker.Clear();   // what the failed one left half written is not written by the next
            }
        }
        return count;
    }

    public static ILogger? Logger(IServiceProvider services) => services.GetService<ILoggerFactory>()?.CreateLogger(typeof(ScheduledRuns).FullName!);
}
