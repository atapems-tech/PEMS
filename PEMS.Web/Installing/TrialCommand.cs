using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Persistence.Services;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;
using PEMS.Web.Definitions;

namespace PEMS.Web.Installing;

/// <summary><c>PEMS.Web.exe trial [--by user] --result file</c>: the program of a new version tries itself on a copy of the database the settings name (<see
/// cref="UpdateTrial"/>); only it holds its migrations. No page is served and no job runs. The result is a file of json. Ends with 0 when one was written,
/// whatever it says.</summary>
public static class TrialCommand
{
    private const string Name = "trial", Connection = "ConnectionStrings:" + DatabaseStart.Connection;
    private const int Good = 0, NotUnderstood = 2;

    public static bool Knows(string[] args) => args is [Name, ..];

    /// <param name="builder">The program with its services, not started.</param>
    public static async Task<int> RunAsync(string[] args, WebApplicationBuilder builder, CancellationToken ct = default)
    {
        var (by, file) = args switch
        {
            [_, "--result", var to] => (null, to), [_, "--by", var who, "--result", var to] => ((string?)who, to), _ => (null, null),
        };
        if (file is null)
        {
            await Console.Error.WriteLineAsync("PEMS.Web trial [--by user] --result file");
            return NotUnderstood;
        }
        var result = await TryAsync(builder, by, ct);
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(result, PemsJson.Options), ct);
        return Good;
    }

    private static async Task<TrialResult> TryAsync(WebApplicationBuilder builder, string? by, CancellationToken ct)
    {
        var (settings, minutes) = (builder.Configuration, builder.Configuration.RequiredInt("Database:MigrationCommandTimeoutMinutes"));
        var own = settings[Connection] ?? "";
        using var logs = LoggerFactory.Create(log => log.AddConsole());
        WebApplication? program = null;
        try
        {
            var backups = new BackupStore(StartBackup.PlacesOf(settings), new DatabaseBackup(own, minutes), logs.CreateLogger<BackupStore>());
            return await new UpdateTrial(backups, minutes, logs.CreateLogger<UpdateTrial>()).RunAsync(new(
                async (copy, _) =>
                {
                    settings[Connection] = copy;   // before the program is built: from here on it knows the copy only
                    program = builder.Build();
                    return await TablesAsync(program.Services, minutes, ct);
                },
                _ => ContentAsync(program!.Services, ct)), by, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logs.CreateLogger(nameof(TrialCommand)).LogError(ex, "The trial could not begin or end.");
            return new(TrialState.Refused, DefaultTexts.Text("update.trial.stopped"), [ex.GetBaseException().Message]);
        }
        finally { if (program is not null) await program.DisposeAsync(); }
    }

    private static async Task<IReadOnlyList<string>> TablesAsync(IServiceProvider services, int minutes, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var script = ScriptAfter(db, [.. await db.Database.GetAppliedMigrationsAsync(ct)]);
        var done = await new DatabaseUpdateService(db, scope.ServiceProvider.GetRequiredService<ILogger<DatabaseUpdateService>>(), minutes).ApplyAsync("Trial", null, ct);
        return done.Succeeded ? TableFingerprints.Batches(script) : throw new InvalidOperationException(done.Message);
    }

    /// <summary>What this program changes in a database where <paramref name="applied"/> ran; empty when nothing.</summary>
    private static string ScriptAfter(PEMSDbContext db, IReadOnlyCollection<string> applied)
    {
        var all = db.Database.GetMigrations().ToList();
        var first = all.FindIndex(m => !applied.Contains(m));
        return first < 0 ? "" : db.GetService<IMigrator>().GenerateScript(first == 0 ? Migration.InitialDatabase : all[first - 1]);
    }

    /// <summary>A problem that the version before told too does not hold the update back.</summary>
    private static async Task<string?> ContentAsync(IServiceProvider services, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var before = await InstallRecord.NewestAsync(db, ct);
        var wasGood = before?.Succeeded != false;
        var told = await services.GetRequiredService<DefinitionInstall>().RunAsync(null, ct);
        db.ChangeTracker.Clear();
        var ended = await InstallRecord.NewestAsync(db, ct);
        await DatabaseStart.ModelsAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<ILogger<DatabaseStart>>(), ct);
        return ended?.Succeeded == false && wasGood ? told : null;
    }
}
