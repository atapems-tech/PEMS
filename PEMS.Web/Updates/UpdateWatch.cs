using System.Diagnostics;
using System.Globalization;
using PEMS.Application.Checks;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;

namespace PEMS.Web.Updates;

/// <summary>What the open program does for an update in the background: it checks the file, has the new version try itself on a copy of the database, and begins
/// at the planned time. Each step is taken up after a restart.</summary>
public sealed class UpdateWatch(ProgramUpdates updates, UpdateChecks checks, ProgramStart start, ILogger<UpdateWatch> log) : BackgroundService
{
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(2), AfterFault = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MostWait = TimeSpan.FromMinutes(15);   // for the updater to unpack
    private static readonly TimeSpan MostDelay = TimeSpan.FromHours(1);     // a server that was off at night does not close in the morning

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!updates.IsPossible) return;
        while (true)
        {
            var pause = Look;
            try { await TurnAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "This step of the update did not work; it is tried again.");
                pause = AfterFault;
            }
            await Task.Delay(pause, stoppingToken);
        }
    }

    private async Task TurnAsync(CancellationToken ct)
    {
        if (updates.Now is not { } state) return;
        switch (state.Stage)
        {
            case UpdateStage.Uploaded: await CheckAsync(state, ct); break;
            case UpdateStage.Checked when state.Unpacked: await TryAsync(state, ct); break;
            case UpdateStage.Checked when DateTime.UtcNow - state.SinceUtc > MostWait:
                updates.Keep([.. updates.Checks, UpdateCheck.Stop("updater"), UpdateCheck.Open("trial", "updater")]);
                Refuse(UpdateStage.Checked);
                break;
            case UpdateStage.Tried when state.StartAtUtc is { } at && DateTime.UtcNow - at > MostDelay: updates.Plan(null, null); break;
            case UpdateStage.Tried when state.StartAtUtc <= DateTime.UtcNow: await BeginAsync(state, ct); break;
            case UpdateStage.Done or UpdateStage.Refused or UpdateStage.WentBack: updates.Close(); break;
        }
    }

    private async Task CheckAsync(UpdateState state, CancellationToken ct)
    {
        var found = await checks.OfFileAsync(updates.FileOf(state), ct);
        updates.Keep(found.Checks);
        if (found.List is { } list && found.MayTry) updates.Goes(UpdateStage.Uploaded, UpdateStage.Checked, with: s => s with { From = list.From!.Product, To = list.Product });
        else Refuse(UpdateStage.Uploaded, s => s with { From = found.List?.From?.Product, To = found.List?.Product });
    }

    /// <summary>Everything was looked at and something of it is not right; the list says what.</summary>
    private void Refuse(UpdateStage from, Func<UpdateState, UpdateState>? with = null)
    {
        var wrong = updates.Checks.Where(c => c.State == CheckState.Stop).ToList();
        foreach (var check in wrong) log.LogWarning("The update is refused, {Check}: {Found}", check.Key, DefaultTexts.In(check.Found, "en"));
        updates.Goes(from, UpdateStage.Refused, "Checks", wrong.Count.ToString(CultureInfo.InvariantCulture), with);
    }

    /// <summary>The time has come. Work that runs is waited for; what is not right any more takes the plan back, and the page says what it is.</summary>
    private async Task BeginAsync(UpdateState state, CancellationToken ct)
    {
        if (state.Back is null)
        {
            var now = await checks.NowAsync(state, null, state.ClosedMinutes, state.By, ct);
            if (ServerCheck.Refusal(now) is { } refusal)
            {
                log.LogWarning("The update does not begin: {Why}", refusal);
                updates.Plan(null, null);
                return;
            }
            if (now.Any(c => c.Key == UpdateChecks.JobsKey && c.State != CheckState.Good)) return;
        }
        start.AskUpdate();
    }

    private async Task TryAsync(UpdateState state, CancellationToken ct)
    {
        var folder = updates.FolderOf(state.To!);
        File.Delete(updates.TrialFile);
        string[] asked = ["trial", .. state.By is { } by ? ["--by", by] : Array.Empty<string>(), "--before", Path.TrimEndingDirectorySeparator(updates.Program), "--result", updates.TrialFile];
        using var trial = Process.Start(new ProcessStartInfo(Path.Combine(folder, InstalledNames.Program), asked) { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true })!;
        try { await trial.WaitForExitAsync(ct); }
        finally
        {
            if (!trial.HasExited) trial.Kill(entireProcessTree: true);
        }
        updates.Keep([.. updates.Checks, .. updates.Trial?.Checks ?? [UpdateCheck.Stop("trial", DefaultTexts.Text("update.fault.Trial"))]]);
        if (updates.Checks.All(c => c.State is CheckState.Good or CheckState.Note)) updates.Goes(UpdateStage.Checked, UpdateStage.Tried);
        else Refuse(UpdateStage.Checked);
    }
}
