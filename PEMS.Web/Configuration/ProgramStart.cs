using PEMS.Domain.Common;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Configuration;

/// <summary>Where a start stands: the web server answers, the database is waited for, it is brought to this version, and then the program is open or the start
/// has stopped. Restoring: a backup comes back, then the program starts again. Updated: a new version is right and waits for the word of the updater.</summary>
public enum StartState { Starting, Waiting, Updating, Ready, Stopped, Restoring, Updated }

/// <summary>The state of this start, written by <see cref="StartWork"/> and read by <see cref="StartGate"/>.</summary>
public sealed class ProgramStart
{
    /// <param name="Told">What everybody may read (<c>start.*</c>).</param>
    /// <param name="Detail">What only this server may read: the reason in the words of the system.</param>
    public sealed record Step(StartState State, TranslatableText Told, string? Detail)
    {
        public DateTime SinceUtc { get; init; } = Clock.UtcNow;
    }

    private readonly TaskCompletionSource _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<(string Backup, string? By, byte[]? Key)> _restore = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile Step _now = new(StartState.Starting, DefaultTexts.Text("start.starting"), null);

    private readonly TaskCompletionSource _update = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Step Now => _now;
    public bool IsReady => _now.State == StartState.Ready;

    /// <summary>Ends when the program is open or its start has stopped.</summary>
    public Task Settled => _settled.Task;

    /// <summary>Ends when an administrator asks for the restore of a backup; <see cref="StartWork"/> waits for it.</summary>
    public Task<(string Backup, string? By, byte[]? Key)> RestoreAsked => _restore.Task;

    /// <summary>False when one is asked for already.</summary>
    /// <param name="key">of an encrypted backup; only in the memory of this process.</param>
    public bool AskRestore(string backup, string? by, byte[]? key = null) => _restore.TrySetResult((backup, by, key));

    /// <summary>Ends when the time of a prepared update has come.</summary>
    public Task UpdateAsked => _update.Task;
    public void AskUpdate() => _update.TrySetResult();

    public void Restores() => Set(new(StartState.Restoring, DefaultTexts.Text("start.restoring"), null));
    public void Waits(string why) => Set(new(StartState.Waiting, DefaultTexts.Text("start.waiting"), why));
    public void Updates() => Set(new(StartState.Updating, DefaultTexts.Text("start.updating"), null));
    public void Installs() => Set(new(StartState.Updating, DefaultTexts.Text("start.installing"), null));
    public void Installed() => Set(new(StartState.Updated, DefaultTexts.Text("start.installing"), null));
    public void Opens() => Set(new(StartState.Ready, DefaultTexts.Text("start.ready"), null));
    public void Stops(StopReason reason, string why) => Set(new(StartState.Stopped, DefaultTexts.Text("start.stopped." + reason), why));

    private void Set(Step step)
    {
        _now = _now.State == step.State ? step with { SinceUtc = _now.SinceUtc } : step;
        if (step.State is StartState.Ready or StartState.Stopped) _settled.TrySetResult();
    }
}
