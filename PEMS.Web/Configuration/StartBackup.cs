using System.Globalization;
using Hangfire;
using Microsoft.AspNetCore.DataProtection;
using PEMS.Persistence.Recovery;
using PEMS.Web.Checks;
using PEMS.Web.Security;

namespace PEMS.Web.Configuration;

/// <summary>Backups of this installation: what belongs to one, and the daily one (<see cref="BackupPlan"/>).</summary>
public static class StartBackup
{
    private const string Daily = "backup-daily";

    public static void AddPemsBackup(this IServiceCollection services, IConfiguration configuration)
    {
        var timeoutMinutes = configuration.RequiredInt("Database:MigrationCommandTimeoutMinutes");
        services.AddSingleton<BackupJob>();
        services.AddSingleton(sp => new BackupStore(PlacesOf(configuration),
            new DatabaseBackup(configuration.GetConnectionString(DatabaseStart.Connection) ?? "", timeoutMinutes), sp.GetRequiredService<ILogger<BackupStore>>()));
    }

    /// <summary>Everything of the data folder but the seal, which belongs to this machine, and the backups and updates themselves.</summary>
    public static BackupPlaces PlacesOf(IConfiguration configuration)
    {
        var databaseFolder = configuration["Database:BackupDirectory"];   // may be empty
        var folders = DataFolders.Of(configuration);
        if (folders.Root is null) return BackupPlaces.DatabaseOnly(databaseFolder);
        var data = new Dictionary<string, string>
        {
            ["settings"] = folders.Settings!, [DataArchive.Secrets] = folders.Secrets!, ["uploads"] = folders.Uploads!, ["keys"] = folders.Keys!,
            [DataArchive.Logs] = folders.Logs!,
        };
        if (StartFiles.StoreOf(configuration) is var store && store != folders.Uploads) data["store"] = store;   // a path of its own: Uploads:Store
        return BackupPlaces.DatabaseOnly(databaseFolder) with
        {
            Folder = folders.Backups, Data = data, FreeMb = MachineChecks.FreeMb, PrivateFile = PrivateFile.Create, Password = () => BackupPasswordSettings.Of(configuration),
            // beside the seal: in no backup, and no restore changes it
            Here = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(folders.Seal!, "backup-keys")), StartFiles.ForThisMachine).CreateProtector("Backup"),
        };
    }

    /// <summary>Brings the daily job to what the plan says now.</summary>
    public static void ScheduleBackups(this IServiceProvider services)
    {
        var jobs = services.GetRequiredService<IRecurringJobManager>();
        if (services.GetRequiredService<BackupStore>().IsWhole && BackupPlan.Of(services.GetRequiredService<IConfiguration>()).DailyAt is { } at)
            jobs.AddOrUpdate<BackupJob>(Daily, job => job.RunAsync(BackupKind.Planned, null), Cron.Daily(at.Hour, at.Minute), new RecurringJobOptions { TimeZone = TimeZoneInfo.Local });
        else jobs.RemoveIfExists(Daily);
    }
}

/// <summary>When a backup is made by itself and how long backups are kept; changed on the page of the backups.</summary>
/// <param name="DailyAt">The time of this server; null: only when somebody asks for one.</param>
public sealed record BackupPlan(TimeOnly? DailyAt, int KeepCount, int KeepDays)
{
    public const string TimeForm = "HH:mm";
    private const string At = "Backup:DailyAt", Count = "Backup:KeepCount", Days = "Backup:KeepDays";

    public static BackupPlan Of(IConfiguration settings) => new(TimeOf(settings[At]), settings.RequiredInt(Count), settings.RequiredInt(Days));

    public static TimeOnly? TimeOf(string? text)
        => TimeOnly.TryParseExact(text, TimeForm, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

    public IReadOnlyDictionary<string, string> Settings() => new Dictionary<string, string>
    {
        [At] = DailyAt?.ToString(TimeForm, CultureInfo.InvariantCulture) ?? "", [Count] = KeepCount.ToString(CultureInfo.InvariantCulture),
        [Days] = KeepDays.ToString(CultureInfo.InvariantCulture),
    };
}

/// <summary>Where <see cref="BackupPassword"/> stands among the settings of this installation. The password itself stands nowhere.</summary>
public static class BackupPasswordSettings
{
    private const string Open = "Backup:OpenKey", Closed = "Backup:ClosedKey";
    public static readonly IReadOnlyList<string> Names = [Open, Closed];

    public static BackupPassword? Of(IConfiguration settings)
        => settings[Open] is { Length: > 0 } open && settings[Closed] is { Length: > 0 } closed ? new(open, closed) : null;

    /// <param name="password">null: from now on the backups are not encrypted.</param>
    public static IReadOnlyDictionary<string, string> Settings(BackupPassword? password)
        => new Dictionary<string, string> { [Open] = password?.OpenKey ?? "", [Closed] = password?.ClosedKey ?? "" };
}

/// <summary>One backup in the background, then the old ones go. It is not tried again by itself: the list says why it failed.</summary>
[AutomaticRetry(Attempts = 0)]
public sealed class BackupJob(BackupStore backups, IConfiguration settings)
{
    public async Task RunAsync(BackupKind kind, string? by)
    {
        await backups.MakeAsync(kind, by, CancellationToken.None);
        var plan = BackupPlan.Of(settings);
        await backups.CleanUpAsync(plan.KeepCount, plan.KeepDays, Updates.WayBackOffer.Lasts(settings), CancellationToken.None);
    }
}
