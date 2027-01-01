using Hangfire;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;
using PEMS.Web.Security;
using Serilog;
using Serilog.Extensions.Logging;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace PEMS.Web.Configuration;

/// <summary>The database of a start: its update service, its context, the job queue in it, and the step that brings it to this version.</summary>
public static class StartDatabase
{
    private const string Connection = "PEMSConnection";

    /// <summary>The one way to install or update the database, for the start, the update page and a package.</summary>
    public static void AddPemsDatabaseUpdate(this IServiceCollection services, IConfiguration configuration)
    {
        var timeoutMinutes = configuration.RequiredInt("Database:MigrationCommandTimeoutMinutes");
        var backupFirst = configuration.RequiredBool("Database:BackupBeforeUpdate");
        var backupDirectory = configuration["Database:BackupDirectory"];   // may be empty: the backup folder of the SQL Server
        services.AddScoped<IDatabaseUpdateService>(sp => new DatabaseUpdateService(
            sp.GetRequiredService<PEMSDbContext>(),
            sp.GetRequiredService<ILogger<DatabaseUpdateService>>(),
            timeoutMinutes,
            backupFirst,
            backupDirectory,
            sp.GetRequiredService<DefinitionInstall>()));
        services.AddPemsInstall(configuration);

        // One start at a time per database: a second instance waits this long for the first
        services.AddSingleton(new StartLockOptions(TimeSpan.FromMinutes(timeoutMinutes)));
    }

    /// <summary>The database is created, if it is missing, before the job queue below connects to it and installs its own tables.</summary>
    public static async Task AddPemsDatabaseAsync(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        await DatabaseInitializer.EnsureDatabaseExistsAsync(
            configuration.GetConnectionString(Connection), Options(configuration), StartLogger());

        // Read when the context is made, not here: a test host names its own database after this line
        builder.Services.AddDbContext<PEMSDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString(Connection), sql => sql.EnableRetryOnFailure()));

        // The queue lives in the database, so a job survives a restart and is tried again when it fails
        builder.Services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(configuration.GetConnectionString(Connection)));
        builder.Services.AddHangfireServer();
        builder.Services.AddMemoryCache();
    }

    /// <summary>A start brings the database to this version in one step: the migrations, then what the definitions of this version bring, once per content.
    /// The accounts come after it, from the settings: the first administrator of an empty user table, and the password reset of a development
    /// machine.</summary>
    public static async Task UpdatePemsDatabaseAsync(this WebApplication app)
    {
        var logger = StartLogger();
        var report = new StartReport(logger);
        await report.RunAsync("database", () => DatabaseInitializer.MigrateAsync(app.Services, Options(app.Configuration), logger));

        using (var scope = app.Services.CreateScope())   // kept in memory, so at every start: what was installed, and the tables of the models that adopt an entity
        {
            await PEMS.Persistence.Definitions.InstalledSeeds.ReadAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>());
            await report.RunAsync("models", () => RecordSchemaApplier.StartAsync(scope.ServiceProvider, app.Logger));
        }

        await using (await StartLock.AcquireAsync(
            app.Configuration.GetConnectionString(Connection), app.Services.GetRequiredService<StartLockOptions>(), logger))
        using (var scope = app.Services.CreateScope())
            await report.RunAsync("accounts", async () =>
            {
                await IdentitySeeder.SeedAsync(scope.ServiceProvider);
                await DevAdminPasswordReset.ResetIfRequestedAsync(scope.ServiceProvider, app.Environment, app.Logger);
            });
        logger.LogInformation("{Summary}", report.Summary());
    }

    /// <summary>Two addresses for monitors, without sign-in and without details: does the database answer, and is every migration of this version
    /// applied.</summary>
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

        app.MapGet("/health/database", async (IDatabaseUpdateService updates) =>
        {
            try
            {
                var state = (await updates.GetStatusAsync()).State;
                return Results.Text(state.ToString(), statusCode: state == DatabaseSetupState.UpToDate
                    ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
            }
            catch
            {
                return Results.Text("Unreachable", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }

    private static DatabaseInitializationOptions Options(IConfiguration configuration) =>
        configuration.GetSection(DatabaseInitializationOptions.SectionName).Get<DatabaseInitializationOptions>() ?? new DatabaseInitializationOptions();

    private static ILogger StartLogger() => new SerilogLoggerFactory(Log.Logger).CreateLogger("DatabaseInitializer");
}
