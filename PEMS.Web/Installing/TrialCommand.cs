using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Application.Checks;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Persistence.Services;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;
using PEMS.Web.Definitions;
using PEMS.Web.Updates;

namespace PEMS.Web.Installing;

/// <summary><c>PEMS.Web.exe trial [--by user] [--before folder] --result file</c>: the program of a new version tries itself on a copy of the database the settings name (<see
/// cref="UpdateTrial"/>); only it holds its migrations. No page is served and no job runs. The result is a file of json. Ends with 0 when one was written,
/// whatever it says. With <c>trial --open --result file</c> it is the version before, asked by the new one in <c>--before</c>: whether it opens the copy as the
/// update left it; the result then is the reason why not, or an empty file. <c>--result -</c> writes the checks to the screen, and <c>--report folder</c> the
/// report for the supplier; then it ends with 1 when the update is refused and with 3 when it cannot be tried here. Docker asks so before a new image.</summary>
public static class TrialCommand
{
    private const string Name = "trial", Connection = "ConnectionStrings:" + DatabaseStart.Connection;
    private const string By = "--by", Before = "--before", Result = "--result", Open = "--open", Report = "--report", Screen = "-";
    private const int Good = 0, Refused = 1, NotUnderstood = 2, NoTrial = 3;

    public static bool Knows(string[] args) => args is [Name, ..];

    /// <param name="builder">The program with its services, not started.</param>
    public static async Task<int> RunAsync(string[] args, WebApplicationBuilder builder, CancellationToken ct = default)
    {
        string? Said(string name) => Array.IndexOf(args, name) is > 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
        if (Said(Result) is not { } file)
        {
            await Console.Error.WriteLineAsync("PEMS.Web trial [--by user] [--before folder] --result file");
            return NotUnderstood;
        }
        if (args.Contains(Open))
        {
            await File.WriteAllTextAsync(file, await OpensAsync(builder, ct), ct);
            return Good;
        }
        var (result, report) = await TryAsync(builder, Said(By), Said(Before), file == Screen, ct);
        if (file == Screen) return await ShowAsync(result, report, Said(Report));
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(result, PemsJson.Options), ct);
        return Good;
    }

    /// <summary>For a person or a script, without a page: each line of the checks, and the report for the supplier in the folder that was named.</summary>
    private static async Task<int> ShowAsync(TrialResult result, (string Name, string Text)? report, string? folder)
    {
        foreach (var check in result.Checks)
            await Console.Out.WriteLineAsync($"[{check.State}] {(check.Name is null ? check.Key : DefaultTexts.In(check.Name, "en"))}: {DefaultTexts.In(check.Found, "en")}");
        if (report is var (name, text) && folder is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, name), text);
            await Console.Out.WriteLineAsync($"Report: {Path.Combine(folder, name)}");
        }
        return result.State == TrialState.Passed ? Good : result.Checks.Any(c => c.Key == UpdateTrial.CopyKey && c.State == CheckState.Stop) ? NoTrial : Refused;
    }

    private static async Task<(TrialResult Result, (string Name, string Text)? Report)> TryAsync(WebApplicationBuilder builder, string? by, string? before, bool isReported,
        CancellationToken ct)
    {
        var (settings, minutes) = (builder.Configuration, builder.Configuration.RequiredInt("Database:MigrationCommandTimeoutMinutes"));
        var own = settings[Connection] ?? "";
        using var logs = LoggerFactory.Create(log => log.AddConsole());
        WebApplication? program = null;
        try
        {
            var backups = new BackupStore(StartBackup.PlacesOf(settings), new DatabaseBackup(own, minutes), logs.CreateLogger<BackupStore>());
            var result = await new UpdateTrial(backups, minutes, logs.CreateLogger<UpdateTrial>()).RunAsync(new(
                async (copy, _) =>
                {
                    settings[Connection] = copy;   // before the program is built: from here on it knows the copy only
                    program = builder.Build();
                    return await TablesAsync(program.Services, minutes, ct);
                },
                _ => ContentAsync(program!.Services, ct),
                before is null ? null : _ => BeforeAsync(program!.Services, before, ct)), by, ct);
            if (program?.Services.GetRequiredService<ShipDecisions>() is { } decisions) result = result with { Conflicts = decisions.Open, Applied = decisions.Applied };
            return (result, isReported && program is not null ? await ReportAsync(program.Services, result, ct) : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logs.CreateLogger(nameof(TrialCommand)).LogError(ex, "The trial could not begin or end.");
            return (TrialResult.Of([UpdateCheck.Stop("tables", ex.GetBaseException().Message)]), null);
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
    private static async Task<IReadOnlyList<ServerCheck>> ContentAsync(IServiceProvider services, CancellationToken ct)
    {
        var decisions = services.GetRequiredService<ShipDecisions>();
        decisions.Begin(services.GetRequiredService<ProgramUpdates>().Decisions, mustFit: false);   // all of them are wanted, not the first
        var wrong = await WrongAsync(services, ct);
        return
        [
            wrong is null ? UpdateCheck.Good(UpdateTrial.Definitions) : UpdateCheck.Stop(UpdateTrial.Definitions, wrong),
            .. decisions.Misfits.Select(m => UpdateCheck.Stop("misfit", m)),
            .. decisions.Open.Select(c => UpdateCheck.Stop("conflict", c.Place)),
            .. decisions.Applied.Count > 0 ? [UpdateCheck.Good("applied", string.Join(", ", decisions.Applied.Select(d => d.Place)))] : Array.Empty<ServerCheck>(),
            .. decisions.Kept.Count > 0 ? [UpdateCheck.Note("kept", string.Join("; ", decisions.Kept))] : Array.Empty<ServerCheck>(),
        ];
    }

    /// <summary>A report that cannot be written takes nothing from the trial.</summary>
    private static async Task<(string Name, string Text)?> ReportAsync(IServiceProvider services, TrialResult result, CancellationToken ct)
    {
        try { return await services.GetRequiredService<VersionReports>().CreateAsync(ct, result); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            services.GetRequiredService<ILogger<VersionReports>>().LogError(ex, "The report could not be written.");
            return null;
        }
    }

    private static async Task<string?> WrongAsync(IServiceProvider services, CancellationToken ct)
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

    /// <summary>Lets the version in <paramref name="folder"/> in, as the way back does, and has it open the copy.</summary>
    private static async Task<(string Version, string? Why)> BeforeAsync(IServiceProvider services, string folder, CancellationToken ct)
    {
        var version = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        using (var scope = services.CreateScope()) await WayBackPass.WriteAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), version, null, ct);
        var file = Path.GetTempFileName();
        try
        {
            // it finds the copy by its name beside its own database, so no connection is handed over
            using var older = Process.Start(new ProcessStartInfo(Path.Combine(folder, InstalledNames.Program), [Name, Open, Result, file])
                { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true })!;
            await older.WaitForExitAsync(ct);
            var why = await File.ReadAllTextAsync(file, ct);
            return (version, older.ExitCode != Good ? $"{older.ExitCode}" : why.Length > 0 ? why : null);
        }
        finally { File.Delete(file); }
    }

    /// <summary>The version before, on the copy: it starts as it does after a way back. Why it could not; empty when it could.</summary>
    private static async Task<string> OpensAsync(WebApplicationBuilder builder, CancellationToken ct)
    {
        var settings = builder.Configuration;
        var own = new SqlConnectionStringBuilder(settings[Connection]);
        own.InitialCatalog = DatabaseFacts.TrialOf(own.InitialCatalog);
        settings[Connection] = own.ConnectionString;
        try
        {
            await using var program = builder.Build();
            using var scope = program.Services.CreateScope();
            var status = await scope.ServiceProvider.GetRequiredService<IDatabaseUpdateService>().GetStatusAsync(ct);
            return status.State != DatabaseSetupState.UpToDate ? status.Summary : await WrongAsync(program.Services, ct) ?? "";
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ex.GetBaseException().Message; }
    }
}
