using Microsoft.Extensions.Logging;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Shared.Updates;

namespace PEMS.Updater;

/// <summary>The part of an update that only the updater can do (plan/adr/0018): it makes the folder of the new version, points the service to it, waits for the
/// answer and points back. It believes only what a trusted key signed: the state names a file and a stage, the versions come from the list in its own copy of
/// that file, and the version that runs from the service. Every stage is taken up where a cut left it.</summary>
public sealed class UpdaterWork(ProgramFolder folder, string instance, int port, UpdateStateFile states, IServices services, ILocalProgram program, TrustedKeySet keys, ILogger log)
{
    private const int Ends = 10;   // looks at a service that stopped, longer than Windows needs to start it again

    public TimeSpan Look { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>A large database takes its time; an update that stands still is taken back after it.</summary>
    public TimeSpan MostTime { get; init; } = TimeSpan.FromHours(4);

    /// <summary>The version before the one that runs, written when an update was done: the only one the way back may lead to. Out of reach of the program.</summary>
    private string Before => Path.Combine(folder.Versions, "before.txt");

    /// <summary>That version, and the one that came after it.</summary>
    private (string Before, string After) Kept => File.ReadAllLines(Before) is [var before, var after] ? (before, after)
        : throw new InvalidOperationException("The record of the version before cannot be read.");

    /// <summary>Out of reach of the program, and there as long as something is left to clean up.</summary>
    private string Copy => Path.Combine(folder.Versions, "update" + UpdateFile.Extension);
    private string Running => Path.GetDirectoryName(services.ProgramOf(instance) ?? throw new InvalidOperationException($"There is no service {instance}."))!;

    /// <summary>One look at the state; true when this updater has to start again as the one of the new version.</summary>
    public async Task<bool> TurnAsync(CancellationToken ct)
    {
        states.Signs();
        if (states.Read() is not { } state) return false;
        switch (state.Stage)
        {
            case UpdateStage.Checked when !state.Unpacked: Unpack(state); break;
            case UpdateStage.Saved: Take(state); break;
            case UpdateStage.Switched: await SwitchAsync(state, ct); break;
            case UpdateStage.GoingBack: await GoBackAsync(state, ct); break;
            case UpdateStage.Done when state.Back is not null ? File.Exists(Before) : File.Exists(Copy): return CleanUp(state);
            case UpdateStage.Refused or UpdateStage.WentBack when File.Exists(Copy): Forget(); break;
        }
        return false;
    }

    private void Unpack(UpdateState state)
    {
        try
        {
            File.Copy(Path.Combine(states.Folder, Path.GetFileName(state.File)), Copy, overwrite: true);
            if (UpdateFile.Check(Copy, Running, keys) is [var wrong, ..])
            {
                Refuse(state, wrong.Problem.ToString(), wrong.Detail);
                return;
            }
            var list = Listed();
            var (target, half) = (FolderOf(list.Product), FolderOf(list.Product) + ".half");
            if (!IsWhole(target, list))
            {
                Delete(half);
                Delete(target);
                if (UpdateFile.Unpack(Copy, Running, half, keys) is { } broken)
                {
                    Refuse(state, broken.Problem.ToString(), broken.Detail);
                    return;
                }
                Directory.Move(half, target);
            }
            if (states.Read() is not { Stage: UpdateStage.Checked } still || still.File != state.File) return;   // given up meanwhile
            states.Write(still with { Unpacked = true, From = list.From!.Product, To = list.Product });
            log.LogInformation("Version {Version} lies beside the running one.", list.Product);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Refuse(state, "NoFolder", ex.Message); }   // no room, or a file in use
    }

    /// <summary>The program is closed and its backup is good: from here on it is the new version or the way back.</summary>
    private void Take(UpdateState state)
    {
        var isRight = state.Back is null ? ListOfCopy() is { } list && IsWhole(FolderOf(list.Product), list) && Same(Running, FolderOf(list.From!.Product))
            : File.Exists(Before) && FolderOf(Kept.Before) is var before && ProductFolder.ListOf(before, keys) is { Ok: true, Value.List: { } own }
                && own.Product == state.To && IsWhole(before, own) && Same(Running, FolderOf(Kept.After));
        if (!isRight) Refuse(state, state.Back is null ? "NotUnpacked" : "NoBefore", null);
        else states.Write(state.Goes(UpdateStage.Switched, DateTime.UtcNow));
    }

    private async Task SwitchAsync(UpdateState state, CancellationToken ct)
    {
        var target = TargetOf(state);
        string? fault;
        try
        {
            await RunAsync(FolderOf(target), ct);
            fault = await WaitAsync(answer => answer.Version == target && answer.State is "Updated" or "Ready", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "The new version could not be started.");
            fault = ex.Message;
        }
        states.Write(fault is null ? state.Goes(UpdateStage.Done, DateTime.UtcNow) : state.Goes(UpdateStage.GoingBack, DateTime.UtcNow, "NotReady", fault));
    }

    /// <summary>The old program finds the stage at its start, restores the backup and writes how it ended.</summary>
    private async Task GoBackAsync(UpdateState state, CancellationToken ct)
    {
        await RunAsync(FolderOf(OriginOf(state)), ct);
        if (await WaitAsync(_ => states.Read()?.Stage != UpdateStage.GoingBack, ct) is { } fault && states.Read() is { Stage: UpdateStage.GoingBack } still)
            states.Write(still.Goes(UpdateStage.NeedsHelp, DateTime.UtcNow, detail: fault));
    }

    private async Task RunAsync(string version, CancellationToken ct)
    {
        if (!Same(Running, version))
        {
            await services.StopAsync(instance, ct);
            services.PointTo(instance, Path.Combine(version, InstalledNames.Program));
        }
        if (services.IsStopped(instance)) services.Start(instance);
    }

    /// <summary>Null when <paramref name="isRight"/>; else why not.</summary>
    private async Task<string?> WaitAsync(Func<ProgramAnswer, bool> isRight, CancellationToken ct)
    {
        var (end, ended, startedAgain) = (DateTime.UtcNow + MostTime, 0, false);
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(Look, ct);
            var answer = await program.StateAsync(port, ct);
            if (isRight(answer ?? new("", null, null))) return null;
            if (answer?.State == "Stopped") return answer.Reason ?? "The program stays closed.";
            ended = answer is null && services.IsStopped(instance) ? ended + 1 : 0;
            if (ended < Ends) continue;
            if (startedAgain) return "The program ends by itself; the reason is in its log.";
            services.Start(instance);   // Windows waits longer each time a program ended
            (ended, startedAgain) = (0, true);
        }
        return $"The program was not ready after {MostTime.TotalHours:0} hours.";
    }

    /// <summary>Keeps this version and the one before it, for the way back. After a way back nothing is before it.</summary>
    private bool CleanUp(UpdateState state)
    {
        var (running, before) = (Running, state.Back is null ? Listed().From!.Product : null);
        foreach (var other in Directory.GetDirectories(folder.Versions).Where(f => !Same(f, running) && (before is null || !Same(f, FolderOf(before))))) Delete(other);
        var (service, updater) = (InstalledNames.UpdaterOf(instance), Path.Combine(running, InstalledNames.Updater));
        var moves = File.Exists(updater) && services.ProgramOf(service) is { } own && !Same(own, updater);
        if (moves) services.PointTo(service, updater);
        services.Lists(instance, Path.GetFileName(running));
        if (before is null) File.Delete(Before);
        else File.WriteAllLines(Before, [before, Path.GetFileName(running)]);
        File.Delete(Copy);
        return moves;
    }

    /// <summary>Nothing of a version that was not taken stays.</summary>
    private void Forget()
    {
        if (ListOfCopy() is { } list && FolderOf(list.Product) is var target && !Same(target, Running))
        {
            Delete(target + ".half");
            Delete(target);
        }
        File.Delete(Copy);
    }

    private void Refuse(UpdateState state, string fault, string? detail)
    {
        log.LogWarning("The update {File} is refused: {Fault} {Detail}", state.File, fault, detail);
        states.Write(state.Goes(UpdateStage.Refused, DateTime.UtcNow, fault, detail));
    }

    private ProductList? ListOfCopy() => File.Exists(Copy) && UpdateFile.Read(Copy, keys) is { Refusal: null, List: { } read } ? read.List : null;

    /// <summary>Where a change leads to and where it came from: by the signed list of the file, or, on the way back, by what this updater wrote itself.</summary>
    private string TargetOf(UpdateState state) => state.Back is null ? Listed().Product : Kept.Before;
    private string OriginOf(UpdateState state) => state.Back is null ? Listed().From!.Product : Kept.After;

    private ProductList Listed() => ListOfCopy() ?? throw new InvalidOperationException("The copy of the update file cannot be read.");

    private string FolderOf(string version) => Path.Combine(folder.Versions, version);

    private static bool IsWhole(string version, ProductList list) => Directory.Exists(version) && ProductFolder.Check(version, list).Count == 0;

    private static bool Same(string a, string b) => Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static void Delete(string version)
    {
        if (Directory.Exists(version)) Directory.Delete(version, recursive: true);
    }
}
