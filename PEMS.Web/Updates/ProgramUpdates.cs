using System.Text.Json;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Configuration;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Checks;
using PEMS.Web.Configuration;

namespace PEMS.Web.Updates;

/// <summary>An update that is over: the checksum of its file, which the supplier knows it by, where it led and what came of it.</summary>
public sealed record EndedUpdate(string Sha256, string? From, string? To, UpdateStage Result, string? Fault, string? Detail, string? By, DateTime AtUtc);

/// <summary>The update of this installation as the program sees it: the file that came in, the state beside it (plan/adr/0018) and the folder of the new
/// version.</summary>
/// <param name="folder">The folder <c>updates</c> of the data folder; null without one.</param>
/// <param name="program">The folder of the running program, <c>versions\2027.1.0</c> of an installation.</param>
public sealed class ProgramUpdates(string? folder, string program, string version)
{
    /// <summary>A file comes in pieces of this size, so the limit of a request stays what it is for everybody.</summary>
    public const int PieceMb = 4;
    public const long Mb = 1 << 20;

    private const int MostEnded = 200;

    private readonly UpdateStateFile? _states = folder is null ? null : new(folder);
    private readonly Lock _one = new();

    /// <summary>The installed version and its folder.</summary>
    public string Version => version;
    public string Program => program;

    /// <summary>Only what the installer made has a folder for each version and the service that changes between them.</summary>
    public bool IsPossible => folder is not null && File.Exists(Path.Combine(Versions, "..", InstalledNames.Record));
    public UpdateState? Now => _states?.Read();

    private string Versions => Path.GetFullPath(Path.Combine(program, ".."));
    private string Coming => Path.Combine(folder!, "upload.part");
    public string RowsFile => Path.Combine(folder!, "rows.json");
    public string TrialFile => Path.Combine(folder!, "trial.json");
    private string EndedFile => Path.Combine(folder!, "history.json");
    public string FileOf(UpdateState state) => Path.Combine(folder!, Path.GetFileName(state.File));
    public string FolderOf(string other) => Path.Combine(Versions, Path.GetFileName(other));

    /// <summary>What the trial found; null before it.</summary>
    public TrialResult? Trial => folder is not null && File.Exists(TrialFile) ? JsonSerializer.Deserialize<TrialResult>(File.ReadAllText(TrialFile), PemsJson.Options) : null;

    /// <summary>The updates that are over, the newest first.</summary>
    public IReadOnlyList<EndedUpdate> Ended => folder is not null && File.Exists(EndedFile)
        ? JsonSerializer.Deserialize<List<EndedUpdate>>(File.ReadAllText(EndedFile), PemsJson.Options) ?? [] : [];

    /// <summary>Enters an update that is over in the history and lets its file go.</summary>
    public void Close()
    {
        lock (_one)
        {
            if (Now is not { IsOver: true } state) return;
            var file = FileOf(state);
            if (!File.Exists(file)) return;
            var ended = new EndedUpdate(ProductFolder.HashOf(file), state.From, state.To, state.Stage, state.Fault, state.Detail, state.By, state.SinceUtc);
            var before = Ended;
            if (before.All(u => u.AtUtc != ended.AtUtc))
            {
                var half = EndedFile + ".half";   // moved to its place whole, so a cut leaves the old one
                File.WriteAllText(half, JsonSerializer.Serialize(before.Prepend(ended).Take(MostEnded), PemsJson.Options));
                File.Move(half, EndedFile, overwrite: true);
            }
            File.Delete(file);
        }
    }

    /// <summary>Adds a piece at its place; one that is sent again replaces itself. False when a piece before it is missing or the drive has no room for the file.</summary>
    public async Task<bool> TakePieceAsync(Stream piece, long at, long whole, CancellationToken ct)
    {
        Directory.CreateDirectory(folder!);
        if (at == 0 && MachineChecks.FreeMb(folder!) is { } free && free < whole / Mb) return false;
        await using var file = new FileStream(Coming, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        if (at < 0 || at > file.Length) return false;
        file.SetLength(at);
        file.Position = at;
        await piece.CopyToAsync(file, ct);
        return true;
    }

    /// <summary>The file is here; the check begins. False while another update is going on, or when nothing came in.</summary>
    public bool Begins(string? by)
    {
        lock (_one)
        {
            if (Now is { IsOver: false } || !File.Exists(Coming)) return false;
            Close();   // the one before, when nobody did it yet
            foreach (var old in new[] { TrialFile, RowsFile }) File.Delete(old);
            var file = "update" + UpdateFile.Extension;
            File.Move(Coming, Path.Combine(folder!, file), overwrite: true);
            _states!.Write(new UpdateState { File = file, By = by }.Goes(UpdateStage.Uploaded, DateTime.UtcNow));
            return true;
        }
    }

    /// <summary>Goes on from <paramref name="from"/>, with what is known by then. False when it is not there any more: somebody gave it up meanwhile.</summary>
    public bool Goes(UpdateStage from, UpdateStage to, string? fault = null, string? detail = null, Func<UpdateState, UpdateState>? with = null)
        => Change(from, state => (with?.Invoke(state) ?? state).Goes(to, DateTime.UtcNow, fault, detail));

    /// <summary>When it is to begin; null takes the plan back.</summary>
    public bool Plan(DateTime? atUtc, string? by) => Change(UpdateStage.Tried, state => state with { StartAtUtc = atUtc, By = by ?? state.By });

    private bool Change(UpdateStage from, Func<UpdateState, UpdateState> change)
    {
        lock (_one)
        {
            if (Now is not { } state || state.Stage != from) return false;
            _states!.Write(change(state));
            return true;
        }
    }
}

public static class StartUpdates
{
    public static void AddPemsUpdates(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new ProgramUpdates(DataFolders.Of(configuration).Updates, AppContext.BaseDirectory, ProductBuild.Of(typeof(ProgramUpdates).Assembly).Version.ToString()));
        services.AddSingleton<UpdateStart>();
        services.AddHostedService<UpdateWatch>();
    }
}
