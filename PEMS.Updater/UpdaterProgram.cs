using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PEMS.Licensing.Crypto;
using PEMS.Shared.Configuration;
using PEMS.Shared.Updates;

namespace PEMS.Updater;

/// <summary>The updater lies in the folder of a version, <c>versions\2027.1.0</c> of the program folder, beside the program it updates; the record of the
/// installation there says which service and which data folder are meant.</summary>
internal static class UpdaterProgram
{
    private static void Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("The updater is a service of Windows; elsewhere the image of the container is the version.");
            Environment.ExitCode = 1;
            return;
        }
        var programs = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(service => service.ServiceName = "PEMS Updater");
        builder.Services.AddSingleton<IServices, WindowsServices>();
        builder.Services.AddSingleton<ILocalProgram, LocalProgram>();
        builder.Services.AddSingleton(TrustedKeySet.OfThisBuild);
        builder.Services.AddSingleton(new ProgramFolder(programs));
        builder.Services.AddHostedService<UpdaterService>();
        builder.Build().Run();
    }
}

/// <summary>The folder of the installation: its record and <c>versions</c>.</summary>
public sealed record ProgramFolder(string Root)
{
    public string Versions => Path.Combine(Root, InstalledNames.Versions);

    /// <summary>The name of the service, its port and the data folder; null until the installer wrote the record.</summary>
    public (string Instance, int Port, string Data)? Record()
    {
        var file = Path.Combine(Root, InstalledNames.Record);
        if (!File.Exists(file)) return null;
        var said = EnvFiles.Parse(File.ReadLines(file));
        return (said["Install:Instance"], int.Parse(said["Install:Port"], CultureInfo.InvariantCulture), said["Data:Directory"]);
    }
}

/// <summary>Looks at the state of the update every two seconds and does its part of it (<see cref="UpdaterWork"/>).</summary>
public sealed class UpdaterService(ProgramFolder folder, IServices services, ILocalProgram program, TrustedKeySet keys, ILogger<UpdaterService> log) : BackgroundService
{
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(2), AfterFault = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var pause = Look;
            try
            {
                if (folder.Record() is { } installation)
                {
                    var states = new UpdateStateFile(Path.Combine(installation.Data, "updates"));
                    if (await new UpdaterWork(folder, installation.Instance, installation.Port, states, services, program, keys, log).TurnAsync(stoppingToken))
                    {
                        log.LogInformation("The updater goes on as the one of the new version.");
                        Environment.Exit(InstalledNames.EndsToStartAgain);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "This step of the update did not work; it is tried again.");
                pause = AfterFault;
            }
            await Task.Delay(pause, stoppingToken);
        }
    }
}
