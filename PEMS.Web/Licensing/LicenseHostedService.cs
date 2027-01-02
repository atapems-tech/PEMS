using PEMS.Licensing;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Licensing;

/// <summary>Verification point V1: the full check at startup, before the application serves requests. No effect when Enforce is false.</summary>
public sealed class LicenseStartupService(LicenseManager manager, LicenceChecker licence, ILogger<LicenseStartupService> log, RunningServers? servers = null)
    : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        if (servers is not null && await servers.OthersAsync(ct) is { Count: > 0 } others)
            log.LogWarning("Another installation works with this database: {Others}. Each installation needs its own; stop one of them.", string.Join(", ", others));
        if (!manager.Settings.Enforce)
        {
            log.LogInformation("Licensing: enforcement is off (Licensing:Enforce=false); nothing is checked or blocked.");
            return;
        }
        try
        {
            var status = await licence.CheckAsync(CheckReason.Startup, ct);
            log.LogInformation("Licensing: startup check finished, state {State}, reasons {Reasons}.", status.State, string.Join(",", status.Reasons));
        }
        catch (Exception ex)
        {
            // Fail restricted, not dead (design 7): an unreadable seal must not crash the host.
            licence.AsksForLicence();
            log.LogError(ex, "Licensing: startup check failed; the application starts in activation-required mode.");
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Verification point V3: re-runs the full check on a Hangfire schedule (registered only when Enforce is true) and reminds of the end.</summary>
public sealed class LicensePeriodicJob(LicenceChecker licence, LicenceReminder reminder)
{
    public async Task RunAsync() => await reminder.TellAsync(await licence.CheckAsync(CheckReason.Periodic));
}
