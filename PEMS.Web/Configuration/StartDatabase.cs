using Hangfire;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Web.Checks;
using PEMS.Web.Definitions;

namespace PEMS.Web.Configuration;

/// <summary>The database of a start: its update service, its context, the job queue in it, and what a monitor may ask (<see
/// cref="DatabaseStart"/> brings it to this version).</summary>
public static class StartDatabase
{
    /// <summary>The one way to install or update the database, for the start, the update page and a package.</summary>
    public static void AddPemsDatabaseUpdate(this IServiceCollection services, IConfiguration configuration)
    {
        var timeoutMinutes = configuration.RequiredInt("Database:MigrationCommandTimeoutMinutes");
        var backupFirst = configuration.RequiredBool("Database:BackupBeforeUpdate");
        services.AddScoped<IDatabaseUpdateService>(sp => new DatabaseUpdateService(
            sp.GetRequiredService<PEMSDbContext>(),
            sp.GetRequiredService<ILogger<DatabaseUpdateService>>(),
            timeoutMinutes,
            backupFirst,
            sp.GetRequiredService<BackupStore>(),
            sp.GetRequiredService<DefinitionInstall>()));
        services.AddPemsBackup(configuration);
        services.AddPemsInstall(configuration);

        // One start at a time per database: a second instance waits this long for the first
        services.AddSingleton(new StartLockOptions(TimeSpan.FromMinutes(timeoutMinutes)));
    }

    public static void AddPemsDatabase(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;

        SystemDefinitionSeeder.HoldShipped(AppContext.BaseDirectory);

        // Read when the context is made, not here: a test host names its own database after this line
        builder.Services.AddDbContext<PEMSDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString(DatabaseStart.Connection), sql => sql.EnableRetryOnFailure()));

        // Connects when it is asked for, after the database is ready. The queue lives in the database, so a job survives a restart and is tried again when it fails
        builder.Services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(configuration.GetConnectionString(DatabaseStart.Connection)));
        builder.Services.AddHangfireServer(options => options.ServerName = DatabaseServerChecks.Running(configuration).Own);   // other programs see it
        builder.Services.AddMemoryCache();
    }

    /// <summary>Longer than a normal start, so a monitor that asks once after a deployment gets the end of the start.</summary>
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(60);

    /// <summary>Three addresses for monitors, without sign-in: does the database answer; are the tables and the definitions of this version installed and the
    /// program open (both without details); and the state with its reason, for this server alone.</summary>
    public static void MapPemsHealth(this WebApplication app)
    {
        app.MapGet("/health", async (PEMSDbContext db) =>
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync("SELECT 1");
                return Results.Text("Healthy");
            }
            catch
            {
                return Results.Text("Unhealthy", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });

        app.MapGet("/health/ready", StartGate.Ready);
        app.MapGet("/health/database", async (ProgramStart start, IDatabaseUpdateService updates, CancellationToken ct) =>
        {
            await Task.WhenAny(start.Settled, Task.Delay(StartWait, ct));
            if (!start.IsReady) return Results.Text(start.Now.State.ToString(), statusCode: StatusCodes.Status503ServiceUnavailable);
            try
            {
                var status = await updates.GetStatusAsync(ct);
                var complete = status.InstallSucceeded ?? false;
                return Results.Text(status.State == DatabaseSetupState.UpToDate && !complete ? "DefinitionsNotComplete" : status.State.ToString(),
                    statusCode: status.State == DatabaseSetupState.UpToDate && complete ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
            }
            catch
            {
                return Results.Text("Unreachable", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }
}
