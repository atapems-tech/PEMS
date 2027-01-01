using PEMS.Persistence.Initialization;
using PEMS.Web.Licensing;

namespace PEMS.Web.Configuration;

/// <summary>The work of a start, once the web server answers: the folders, the database, then every background service of the program, and the program opens.
/// A failure leaves the page of the start with its reason (<see cref="StartGate"/>); the process stays, so nothing starts it again and again.</summary>
public sealed class StartWork(IServiceProvider services, ProgramStart start, IHostApplicationLifetime host, ILogger<StartWork> log) : BackgroundService
{
    private const string AfterDatabase = "after-database";
    private readonly List<IHostedService> _running = [];

    /// <summary>The last step before the program is built: each hosted service registered so far reads the database, so it starts after it.</summary>
    public static void Register(IServiceCollection services)
    {
        foreach (var one in services.Where(s => s.ServiceType == typeof(IHostedService) && !s.IsKeyedService).ToList())
        {
            services.Remove(one);
            services.Add(one switch
            {
                { ImplementationInstance: { } made } => new ServiceDescriptor(typeof(IHostedService), AfterDatabase, made),
                { ImplementationFactory: { } make } => new ServiceDescriptor(typeof(IHostedService), AfterDatabase, (sp, _) => make(sp), one.Lifetime),
                _ => new ServiceDescriptor(typeof(IHostedService), AfterDatabase, one.ImplementationType!, one.Lifetime),
            });
        }
        services.AddSingleton<ProgramStart>();
        services.AddSingleton<DatabaseStart>();
        services.AddHostedService<StartWork>();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var listening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (host.ApplicationStarted.Register(listening.SetResult)) await listening.Task.WaitAsync(stoppingToken);
            CheckFolders(services.GetRequiredService<DataFolders>());
            await services.GetRequiredService<DatabaseStart>().RunAsync(stoppingToken);
            await StartServicesAsync(stoppingToken);
            services.ScheduleLicenceCheck();
            services.ScheduleApiCleanUp();
            start.Opens();
            log.LogInformation("The program is open.");
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            log.LogCritical(ex, "The program stays closed. Put the reason right, then start it again; every step is safe to run again.");
            await StopServicesAsync(CancellationToken.None);
            start.Stops((ex as StartStopException)?.Reason ?? StopReason.Failed, ex.GetBaseException().Message);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await StopServicesAsync(cancellationToken);
    }

    private static void CheckFolders(DataFolders folders)
    {
        if (folders.Refused() is { Count: > 0 } refused)
            throw new StartStopException(StopReason.Folders, "Give the account of this program the right to change these folders: "
                + string.Join("; ", refused.Select(r => $"{r.Key} ({r.Value})")));
    }

    private async Task StartServicesAsync(CancellationToken ct)
    {
        foreach (var service in services.GetKeyedServices<IHostedService>(AfterDatabase))
        {
            await service.StartAsync(ct);
            _running.Add(service);
            if (service is BackgroundService { ExecuteTask: { } work })
                _ = work.ContinueWith(t => log.LogCritical(t.Exception, "The background service {Service} ended with an error; it works again after a restart.",
                    service.GetType().Name), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    private async Task StopServicesAsync(CancellationToken ct)
    {
        foreach (var service in Enumerable.Reverse(_running))
            try { await service.StopAsync(ct); }
            catch (Exception ex) { log.LogWarning(ex, "The background service {Service} did not stop well.", service.GetType().Name); }
        _running.Clear();
    }
}
