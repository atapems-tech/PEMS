using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.Web.Configuration;
using PEMS.Web.Licensing;

namespace PEMS.Web.Updates;

/// <summary>What the closed program does for an update, for <see cref="StartWork"/>: the old version makes the backup and brings it back, the new one shows that
/// it is right before anybody works in it. Between the two the updater changes the service over (PEMS.Updater).</summary>
public sealed class UpdateStart(ProgramUpdates updates, ProgramStart start, BackupStore backups, OwnSettings own, IServiceScopeFactory scopes,
    LicenceChecker licence, IConfiguration settings, ILogger<UpdateStart> log)
{
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MostWait = TimeSpan.FromMinutes(10);   // for the updater to take it over

    private UpdateRows Rows => new(settings.GetConnectionString(DatabaseStart.Connection) ?? "", settings.RequiredInt("Database:MigrationCommandTimeoutMinutes"));

    /// <summary>Before the database is opened: an update that is under way goes on first. True when the process has to start afresh, because a backup came
    /// back.</summary>
    public async Task<bool> TakeUpAsync(CancellationToken ct)
    {
        while (updates.Now is { IsClosed: true } state)
        {
            var isNew = state.To == updates.Version;
            switch (state.Stage)
            {
                case UpdateStage.Switched when isNew: return false;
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
            if (updates.Trial?.State == TrialState.NotTried)
            {
                using var scope = scopes.CreateScope();
                await Rows.KeepAsync(updates.RowsFile, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), ct);
            }
            var backup = await backups.MakeAsync(BackupKind.BeforeUpdate, state.By, ct);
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

    /// <summary>The database is at this version: the rows are still there, and the updater says that the update is done.</summary>
    public async Task ConfirmAsync(CancellationToken ct)
    {
        if (updates.Now is not { Stage: UpdateStage.Switched } state || state.To != updates.Version) return;
        if (File.Exists(updates.RowsFile))
        {
            using var scope = scopes.CreateScope();
            if (await Rows.LostAsync(updates.RowsFile, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), ct) is { Count: > 0 } lost)
                throw new StartStopException(StopReason.Failed, "The update lost data: " + string.Join("; ", lost));
        }
        start.Installed();
        await ChangeAsync(state, ct);
        if (updates.Now?.Stage != UpdateStage.Done) await Task.Delay(Timeout.Infinite, ct);   // it goes back; the updater stops this process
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
        start.Restores();
        await licence.ExpectRestoreAsync(state.Backup ?? "");
        var ended = await backups.RestoreAsync(state.Backup ?? "", state.By);
        if (ended.State != RestoreState.Done) throw new StartStopException(StopReason.Restore, ended.Reason ?? "");
        own.KeepConnection(DatabaseStart.Connection);
        updates.Goes(state.Stage, UpdateStage.WentBack);
    }
}
