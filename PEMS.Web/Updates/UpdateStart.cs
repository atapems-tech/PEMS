using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.Web.Configuration;
using PEMS.Web.Licensing;

namespace PEMS.Web.Updates;

/// <summary>What the closed program does for an update, for <see cref="StartWork"/>: the old version makes the backup and brings it back, the new one shows that
/// it is right before anybody works in it. Between the two the updater changes the service over (PEMS.Updater).</summary>
public sealed class UpdateStart(ProgramUpdates updates, ProgramStart start, BackupStore backups, OwnSettings own, LicenceChecker licence, IServiceScopeFactory scopes,
    ShipDecisions decisions, ILogger<UpdateStart> log)
{
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MostWait = TimeSpan.FromMinutes(10);   // for the updater to take it over

    /// <summary>Before the database is opened: an update that is under way goes on first. True when the process has to start afresh, because a backup came
    /// back.</summary>
    public async Task<bool> TakeUpAsync(CancellationToken ct)
    {
        while (updates.Now is { IsClosed: true } state)
        {
            var isNew = state.To == updates.Version;
            switch (state.Stage)
            {
                case UpdateStage.Switched when isNew && state.Back is { Restore: { } before, IsRestored: false }:
                    await RestoreAsync(before, state);
                    updates.Goes(UpdateStage.Switched, UpdateStage.Switched, with: s => s with { Back = s.Back! with { IsRestored = true } });
                    return true;
                case UpdateStage.Switched when isNew:
                    decisions.Begin(updates.Decisions, mustFit: state.Back is null);
                    return false;
                case UpdateStage.NeedsHelp when isNew: throw new StartStopException(StopReason.Restore, state.Detail ?? "");
                case UpdateStage.GoingBack or UpdateStage.NeedsHelp when !isNew:
                    await GoBackAsync(state);
                    return true;
                default:
                    start.Installs();
                    await ChangeAsync(state, ct);
                    break;
            }
        }
        return false;
    }

    /// <summary>Nobody works in the program any more: the backup, then the updater takes over and stops this process. It comes back when the update is refused
    /// after all.</summary>
    public async Task SaveAsync(CancellationToken ct)
    {
        if (updates.Now is not { Stage: UpdateStage.Tried } state) return;
        try
        {
            var backup = await backups.MakeAsync(state.Back is null ? BackupKind.BeforeUpdate : BackupKind.BeforeWayBack, state.By, ct);
            if (state.Back is { Restore: null }) await LetInAsync(state.To!, state.By, ct);
            updates.Goes(UpdateStage.Tried, UpdateStage.Saved, with: s => s with { Backup = backup.Id });
            log.LogWarning("{User} updates {From} to {To}; the backup is {Backup}.", state.By, state.From, state.To, backup.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No backup could be made, so the update does not begin.");
            updates.Goes(UpdateStage.Tried, UpdateStage.Refused, "NoBackup", ex.GetBaseException().Message);
        }
        await TakeUpAsync(ct);
    }

    /// <summary>The database is at this version, and the updater says that the update is done.</summary>
    public async Task ConfirmAsync(CancellationToken ct)
    {
        if (updates.Now is { Stage: UpdateStage.Switched } state && state.To == updates.Version)
        {
            start.Installed();
            await ChangeAsync(state, ct);
        }
        else if (updates.Now is not { Stage: UpdateStage.Done } before || before.To != updates.Version) return;
        if (updates.Now is { Stage: UpdateStage.Done } done) updates.KeepBefore(done);   // at every start of it, so a cut leaves no gap
        else await Task.Delay(Timeout.Infinite, ct);   // it goes back; the updater stops this process
    }

    private async Task ChangeAsync(UpdateState from, CancellationToken ct)
    {
        var end = DateTime.UtcNow + MostWait;
        while (updates.Now?.Stage == from.Stage)
        {
            await Task.Delay(Look, ct);
            if (from.Stage == UpdateStage.Saved && DateTime.UtcNow > end) updates.Goes(UpdateStage.Saved, UpdateStage.Refused, "NoUpdater");
        }
    }

    private async Task GoBackAsync(UpdateState state)
    {
        log.LogWarning("The version {To} did not open: {Detail} The backup {Backup} comes back.", state.To, state.Detail, state.Backup);
        await RestoreAsync(state.Backup ?? "", state);
        updates.Goes(state.Stage, UpdateStage.WentBack);
    }

    private async Task RestoreAsync(string backup, UpdateState state)
    {
        start.Restores();
        await licence.ExpectRestoreAsync(backup);
        var ended = await backups.RestoreAsync(backup, state.By);
        if (ended.State != RestoreState.Done) throw new StartStopException(StopReason.Restore, ended.Reason ?? "");
        own.KeepConnection(DatabaseStart.Connection);
    }

    /// <summary>The older version may open the database as it is.</summary>
    private async Task LetInAsync(string version, string? by, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await WayBackPass.WriteAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), version, by, ct);
    }
}
