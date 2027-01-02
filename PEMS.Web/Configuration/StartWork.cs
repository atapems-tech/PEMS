using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.Web.Licensing;
using PEMS.Web.Updates;

namespace PEMS.Web.Configuration;

/// <summary>The work of a start, once the web server answers: the folders, the database, then every background service of the program, and the program opens.
/// A failure leaves the page of the start with its reason (<see cref="StartGate"/>); the process stays, so nothing starts it again and again.</summary>
public sealed class StartWork(IServiceProvider services, ProgramStart start, IHostApplicationLifetime host, ILogger<StartWork> log) : BackgroundService
{
    private const string AfterDatabase = "after-database";
    private static readonly TimeSpan LastAnswers = TimeSpan.FromSeconds(3);   // the pages that are on their way, the one of who asked among them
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
            await TakeUpRestoreAsync(stoppingToken);
            var update = services.GetRequiredService<UpdateStart>();
            if (await update.TakeUpAsync(stoppingToken)) StartAgain();
            await services.GetRequiredService<DatabaseStart>().RunAsync(stoppingToken);
            await update.ConfirmAsync(stoppingToken);
            await StartServicesAsync(stoppingToken);
            services.ScheduleLicenceCheck();
            services.ScheduleApiCleanUp();
            services.ScheduleBackups();
            start.Opens();
            log.LogInformation("The program is open.");

            if (await Task.WhenAny(start.RestoreAsked, start.UpdateAsked).WaitAsync(stoppingToken) == start.UpdateAsked)
            {
                start.Installs();
                await CloseAsync();
                await update.SaveAsync(stoppingToken);
                StartAgain();
            }
            var (backup, by, key) = await start.RestoreAsked;
            await RestoreAsync(backup, by, key);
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

    /// <summary>A restore the last run did not finish: the state before it comes back first.</summary>
    private async Task TakeUpRestoreAsync(CancellationToken ct)
    {
        var backups = services.GetRequiredService<BackupStore>();
        if (backups.LastRestore is not { State: RestoreState.Running or RestoreState.NeedsHelp }) return;
        start.Restores();
        if (await backups.TakeUpAsync(ct) is { State: not RestoreState.NotStarted } ended) StartAgain(ended);
    }

    /// <summary>Nobody works in the program and no job runs while the database and the files change; then the process starts afresh, because settings, keys
    /// and definitions are in its memory.</summary>
    private async Task RestoreAsync(string backup, string? by, byte[]? key)
    {
        log.LogWarning("{User} restores the backup {Backup}; the program is closed until it is done.", by, backup);
        start.Restores();
        await CloseAsync();
        await services.GetRequiredService<LicenceChecker>().ExpectRestoreAsync(backup);
        StartAgain(await services.GetRequiredService<BackupStore>().RestoreAsync(backup, by, key));
    }

    private async Task CloseAsync()
    {
        await Task.Delay(LastAnswers);
        await StopServicesAsync(CancellationToken.None);
    }

    /// <summary>The service of Windows, IIS and Docker all start a program again that ends with an error.</summary>
    private static void StartAgain() => Environment.Exit(InstalledNames.EndsToStartAgain);

    private void StartAgain(RestoreRecord ended)
    {
        if (ended.State == RestoreState.NeedsHelp) throw new StartStopException(StopReason.Restore, ended.Reason ?? "");
        if (ended.State == RestoreState.Done)
        {
            var own = services.GetRequiredService<OwnSettings>();
            own.KeepConnection(DatabaseStart.Connection);
            own.KeepAsNow(BackupPasswordSettings.Names);   // the backup may know an older password, or none
        }
        log.LogWarning("The restore of {Backup} ended: {State}. {Reason} The program starts again.", ended.Backup, ended.State, ended.Reason);
        StartAgain();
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
