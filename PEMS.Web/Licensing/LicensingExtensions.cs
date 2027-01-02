using Hangfire;
using PEMS.Licensing;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Fingerprint;
using PEMS.Licensing.Seal;
using PEMS.Persistence.Licensing;
using PEMS.Shared.Configuration;
using PEMS.Web.Checks;
using PEMS.Web.Configuration;
using PEMS.Web.Installing;

namespace PEMS.Web.Licensing;

public static class LicensingExtensions
{
    /// <summary>Reads <c>Licensing:*</c> (all Required*, defined in every env/*.env) and registers the single licensing engine.</summary>
    public static IServiceCollection AddPemsLicensing(this IServiceCollection services, IConfiguration configuration)
    {
        var build = ProductBuild.Of(typeof(LicensingExtensions).Assembly);
        var settings = new LicensingSettings(
            configuration.RequiredBool("Licensing:Enforce") || build.IsRelease,
            SealDirectory(configuration),
            configuration.RequiredInt("Licensing:PeriodicCheckHours"),
            configuration.RequiredInt("Licensing:HeartbeatHours"),
            configuration.RequiredInt("Licensing:ClockToleranceMinutes"),
            configuration.RequiredInt("Licensing:WarningDays"),
            configuration.RequiredInt("Licensing:RestoreGraceHours"),
            configuration.Required("Licensing:HostMachineIdPath"),
            build.Version.ToString(), $"{build.BuildDate:O}",
            configuration[Installation.InstanceVariable] ?? InstallAnswers.DefaultInstance);

        services.AddSingleton(settings);
        services.AddSingleton(TrustedKeySet.OfThisBuild());
        services.AddSingleton<LicenseStateHolder>();

        var directory = settings.ResolveSealDirectory();
        services.AddSingleton<IInstallKeyStore>(OperatingSystem.IsWindows() ? new CngInstallKeyStore(settings.Instance) : new FileInstallKeyStore(directory));
        services.AddSingleton(sp => new SealService(
            new ISealStore[] { new DbSealStore(sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<TimeProvider>()),
                new FileSealStore(directory) },
            // The file sink is first on purpose: it is authoritative and works before the database exists (design 4.4).
            new ILicenseEventSink[] { new FileEventSink(directory), new DbEventSink(sp.GetRequiredService<IServiceScopeFactory>()) },
            sp.GetRequiredService<IInstallKeyStore>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new LicenseManager(settings, sp.GetRequiredService<SealService>(), sp.GetRequiredService<IInstallKeyStore>(),
            () => OperatingSystem.IsWindows() ? new WindowsSignalSource() : new LinuxSignalSource("/", settings.HostMachineIdPath),
            sp.GetRequiredService<TrustedKeySet>()));
        services.AddSingleton(DatabaseServerChecks.Running(configuration));
        services.AddSingleton<LicenceChecker>();
        services.AddScoped<LicenceReminder>();
        services.AddScoped<LicensePeriodicJob>();
        services.AddHostedService<LicenseStartupService>();
        return services;
    }

    /// <summary>"auto" is the folder seal of the data folder; without one the licence engine knows the place.</summary>
    private static string SealDirectory(IConfiguration configuration)
    {
        var folders = DataFolders.Of(configuration);
        var setting = configuration.Required("Licensing:SealDirectory");
        if (folders.Root is null) return setting;
        return setting.Equals("auto", StringComparison.OrdinalIgnoreCase) ? folders.Seal! : folders.PathOf(setting, folders.Root);
    }

    /// <summary>Adds V2 only when the licence is checked: in a release, and where a development build is set so.</summary>
    public static void UsePemsLicensing(this WebApplication app)
    {
        if (app.Services.GetRequiredService<LicensingSettings>().Enforce) app.UseMiddleware<LicenseGateMiddleware>();
    }

    /// <summary>Schedules V3 only when enforcement is on. The queue lives in the database, so this runs once the database is ready.</summary>
    public static void ScheduleLicenceCheck(this IServiceProvider services)
    {
        if (services.GetRequiredService<LicensingSettings>() is { Enforce: true } settings)
            services.GetRequiredService<IRecurringJobManager>()
                .AddOrUpdate<LicensePeriodicJob>("licensing-periodic-check", j => j.RunAsync(), Cron.HourInterval(settings.PeriodicCheckHours));
    }
}
