using Microsoft.Data.SqlClient;
using PEMS.Application.Checks;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Configuration;

/// <summary>The database of a start: waits until it answers, with growing pauses, then brings it to this version.</summary>
public sealed class DatabaseStart(IServiceScopeFactory scopes, IConfiguration configuration, IWebHostEnvironment environment, StartLockOptions wait,
    ProgramStart start, SetupCode setup, ILogger<DatabaseStart> log)
{
    public const string Connection = "PEMSConnection";

    private readonly DatabaseInitializationOptions _options =
        configuration.GetSection(DatabaseInitializationOptions.SectionName).Get<DatabaseInitializationOptions>() ?? new DatabaseInitializationOptions();

    /// <summary>2, 4, 8, 16, 32 seconds, then a minute.</summary>
    public static TimeSpan Pause(int attempt) => TimeSpan.FromSeconds(attempt < 5 ? 2 << attempt : 60);

    /// <summary>Throws when the database answers and cannot be brought to this version.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
            try
            {
                if (await MissingAsync(ct) is { } missing) start.Waits(missing);
                else
                {
                    start.Updates();
                    await UpdateAsync(ct);
                    return;
                }
                await PauseAsync(attempt, missing, ct);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or StartStopException))
            {
                // gone before or in the middle of the work: every step is safe to run again
                if (!await IsAwayAsync(ct)) throw;
                start.Waits(ex.GetBaseException().Message);
                await PauseAsync(attempt, ex.GetBaseException().Message, ct);
            }
    }

    private string ConnectionString => configuration.GetConnectionString(Connection) is { Length: > 0 } text ? text
        : throw new StartStopException(StopReason.Database, $"ConnectionStrings:{Connection} is not set.");

    private Task PauseAsync(int attempt, string why, CancellationToken ct)
    {
        log.LogWarning("The database does not answer; the next try follows in {Seconds} s. {Why}", Pause(attempt).TotalSeconds, why);
        return Task.Delay(Pause(attempt), ct);
    }

    /// <summary>Makes the database when it is missing and may be made; what is still missing then, null when it can be opened.</summary>
    private async Task<string?> MissingAsync(CancellationToken ct)
    {
        var facts = await DatabaseFacts.ReadAsync(ConnectionString, ct);
        if (!facts.Exists && _options.CreateIfMissing && !DatabaseChecks.IsTooOld(facts))
        {
            await DatabaseInitializer.EnsureDatabaseExistsAsync(ConnectionString, _options, log, ct);
            facts = await DatabaseFacts.ReadAsync(ConnectionString, ct);
        }
        if (facts.MayOpen) return null;
        var refusal = ServerCheck.Refusal(DatabaseChecks.Of(facts, backup: false)) ?? $"The database {facts.Database} does not exist.";
        return DatabaseChecks.IsTooOld(facts) ? throw new StartStopException(StopReason.Database, refusal) : refusal;
    }

    private async Task<bool> IsAwayAsync(CancellationToken ct)
    {
        try { return !(await DatabaseFacts.ReadAsync(ConnectionString, ct)).MayOpen; }
        catch (SqlException ex)
        {
            log.LogInformation(ex, "The database server does not answer now.");
            return true;
        }
    }

    /// <summary>The migrations, then what the definitions of this version bring, once per content. The accounts come after it, from the settings: the first
    /// administrator of an empty user table, and the password reset of a development machine.</summary>
    private async Task UpdateAsync(CancellationToken ct)
    {
        var report = new StartReport(log);
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        await report.RunAsync("database", () => DatabaseInitializer.MigrateAsync(services, _options, log, ct));

        await report.RunAsync("models", () => ModelsAsync(services, log, ct));

        await using (await StartLock.AcquireAsync(ConnectionString, wait, log, ct))
            await report.RunAsync("accounts", async () =>
            {
                if (await IdentitySeeder.SeedAsync(services)) await OpenSetupAsync(services, ct);
                else setup.Closes();
                await DevAdminPasswordReset.ResetIfRequestedAsync(services, environment, log);
            });
        log.LogInformation("{Summary}", report.Summary());
    }

    /// <summary>Kept in memory, so at every start: what was installed, and the tables of the models that adopt an entity.</summary>
    internal static async Task<string?> ModelsAsync(IServiceProvider services, ILogger log, CancellationToken ct)
    {
        await InstalledSeeds.ReadAsync(services.GetRequiredService<PEMSDbContext>(), ct);
        return await RecordSchemaApplier.StartAsync(services, log, ct);
    }

    private async Task OpenSetupAsync(IServiceProvider services, CancellationToken ct)
    {
        try { setup.Opens(setup.ByLicence ? await services.GetRequiredService<ILicencePageService>().KeyAsync(ct) : null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StartStopException(StopReason.Folders, $"The file {setup.FilePath} could not be written: {ex.Message}");
        }
    }
}
