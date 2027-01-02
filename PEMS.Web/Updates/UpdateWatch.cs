using System.Diagnostics;
using System.Globalization;
using PEMS.Licensing;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.Web.Checks;
using PEMS.Web.Configuration;

namespace PEMS.Web.Updates;

/// <summary>What the open program does for an update in the background: it checks the file, has the new version try itself on a copy of the database, and begins
/// at the planned time. Each step is taken up after a restart.</summary>
public sealed class UpdateWatch(ProgramUpdates updates, LicenseManager licence, ProgramStart start, ILogger<UpdateWatch> log) : BackgroundService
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
            case UpdateStage.Checked when DateTime.UtcNow - state.SinceUtc > MostWait: updates.Goes(UpdateStage.Checked, UpdateStage.Refused, "NoUpdater"); break;
            case UpdateStage.Tried when state.StartAtUtc is { } at && DateTime.UtcNow - at > MostDelay: updates.Plan(null, null); break;
            case UpdateStage.Tried when state.StartAtUtc <= DateTime.UtcNow: start.AskUpdate(); break;
            case UpdateStage.Done or UpdateStage.Refused or UpdateStage.WentBack: updates.Close(); break;
        }
    }

    private async Task CheckAsync(UpdateState state, CancellationToken ct)
    {
        var file = updates.FileOf(state);
        if (await RefusalAsync(file, ct) is (var fault, var detail))
        {
            log.LogWarning("The update file is refused: {Fault} {Detail}", fault, detail);
            updates.Goes(UpdateStage.Uploaded, UpdateStage.Refused, fault, detail);
            return;
        }
        var list = UpdateFile.Read(file, UpdateKeys.Embedded).List!.List;
        updates.Goes(UpdateStage.Uploaded, UpdateStage.Checked, with: s => s with { From = list.From!.Product, To = list.Product });
    }

    private async Task<(string Fault, string? Detail)?> RefusalAsync(string file, CancellationToken ct)
    {
        var (read, wrong) = UpdateFile.Read(file, UpdateKeys.Embedded);
        if (wrong is not null) return (wrong.Problem.ToString(), wrong.Detail);
        var list = read!.List;
        if (Way(list, updates.Version) is { } way) return way;
        if (UpdateFile.Check(file, updates.Program, UpdateKeys.Embedded) is { } broken) return (broken.Problem.ToString(), broken.Detail);

        var installed = ProductFolder.ListOf(updates.Program, UpdateKeys.Embedded).Value!.List.Parts;
        var all = list.Parts.Concat(installed.Where(p => p.Kind != ListPart.Core && list.Parts.All(n => n.Name != p.Name)));
        if (VersionOrder.Misfit(all, list.Product) is { } part) return ("Misfit", $"{part.Name} {part.Version}");
        if (list is { Free: not true, BuildDate: { } built } && !await licence.IsBuildEntitledAsync(new DateTimeOffset(built, TimeOnly.MinValue, TimeSpan.Zero), ct: ct))
            return ("Licence", built.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var needed = list.Files.Sum(f => f.Size) / ProgramUpdates.Mb + 1;
        return MachineChecks.FreeMb(updates.Program) < needed ? ("NoRoom", needed.ToString(CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>Why this update does not start from the installed version, with the version that comes first; null when it does.</summary>
    public static (string Fault, string? Detail)? Way(ProductList list, string installed)
        => VersionOrder.Compare(list.Product, installed) <= 0 ? ("Older", list.Product)
            : list.From!.Product == installed ? null
            : VersionOrder.Compare(installed, list.OldestOrigin ?? installed) < 0 ? ("StepFirst", list.OldestOrigin) : ("OtherOrigin", list.From.Product);

    private async Task TryAsync(UpdateState state, CancellationToken ct)
    {
        var folder = updates.FolderOf(state.To!);
        File.Delete(updates.TrialFile);
        string[] asked = state.By is { } by ? ["trial", "--by", by, "--result", updates.TrialFile] : ["trial", "--result", updates.TrialFile];
        using var trial = Process.Start(new ProcessStartInfo(Path.Combine(folder, InstalledNames.Program), asked) { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true })!;
        try { await trial.WaitForExitAsync(ct); }
        finally
        {
            if (!trial.HasExited) trial.Kill(entireProcessTree: true);
        }
        if (updates.Trial is { State: not TrialState.Refused }) updates.Goes(UpdateStage.Checked, UpdateStage.Tried);
        else updates.Goes(UpdateStage.Checked, UpdateStage.Refused, "Trial", trial.ExitCode.ToString(CultureInfo.InvariantCulture));
    }
}
