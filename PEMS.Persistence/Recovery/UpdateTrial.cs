using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Recovery;

public enum TrialState { Passed, Refused }

/// <summary>What a trial found. An older version of the program reads it, so a field keeps its name.</summary>
/// <param name="Lines">Each loss, or the words of the program that stopped; names of tables and columns, never a value.</param>
/// <param name="Tables">How many tables were compared, with <paramref name="Rows"/> rows.</param>
public sealed record TrialResult(TrialState State, TranslatableText Told, IReadOnlyList<string> Lines, int Tables = 0, long Rows = 0);

/// <summary>What this version does to a database, in its two steps.</summary>
/// <param name="Tables">Runs the pending migrations on the database of a connection string and returns the statements that ran.</param>
/// <param name="Content">Then installs the definitions there; what went wrong, null when nothing did.</param>
public sealed record TrialSteps(Func<string, CancellationToken, Task<IReadOnlyList<string>>> Tables, Func<CancellationToken, Task<string?>> Content);

/// <summary>Tries an update on a copy of the database: a backup that was read back, restored into the trial database, brought to this version and compared. The
/// own database is only read. An update that cannot be tried is refused.</summary>
public sealed class UpdateTrial(BackupStore backups, int timeoutMinutes, ILogger<UpdateTrial> log)
{
    public async Task<TrialResult> RunAsync(TrialSteps steps, string? by, CancellationToken ct)
    {
        if (await backups.NoTrialAsync(ct) is { } refusal) return new(TrialState.Refused, refusal, []);
        var backup = await backups.MakeAsync(BackupKind.BeforeUpdate, by, ct);
        try
        {
            return await backups.OnTrialAsync(backup, copy => TryAsync(steps, copy, ct), ct);
        }
        catch (SqlException ex) when (DatabaseBackup.IsNoTrial(ex))
        {
            log.LogWarning(ex, "The update is refused: it cannot be tried in {Trial}.", backups.Trial);
            return new(TrialState.Refused, DefaultTexts.Format("update.trial.none", backups.Trial), [ex.Message]);
        }
    }

    private async Task<TrialResult> TryAsync(TrialSteps steps, string copy, CancellationToken ct)
    {
        var before = await ReadAsync(copy, ct);
        TrialResult Ended(TrialState state, string text, IReadOnlyList<string> lines)
            => new(state, DefaultTexts.Text(text), lines, before.Count, before.Values.Sum(t => t.Rows));
        try
        {
            var ran = await steps.Tables(copy, ct);
            var now = ran.Count == 0 ? before : await ReadAsync(copy, ct);
            if (TableFingerprints.Lost(before, now, TableFingerprints.NamedIn(ran)) is { Count: > 0 } lost) return Ended(TrialState.Refused, "update.trial.lost", lost);

            if (await steps.Content(ct) is { } wrong) return Ended(TrialState.Refused, "update.trial.problems", [wrong]);
            // the definitions write their own rows, so only what is gone counts here
            var gone = TableFingerprints.Lost(now, await ReadAsync(copy, ct), values: false);
            return gone.Count > 0 ? Ended(TrialState.Refused, "update.trial.lost", gone) : Ended(TrialState.Passed, "update.trial.passed", []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "The trial of the update stopped.");
            return Ended(TrialState.Refused, "update.trial.stopped", [ex.GetBaseException().Message]);
        }
    }

    private async Task<Dictionary<string, TableFingerprints.Table>> ReadAsync(string copy, CancellationToken ct)
    {
        await using var connection = new SqlConnection(copy);
        await connection.OpenAsync(ct);
        return await TableFingerprints.ReadAsync(connection, timeoutMinutes * 60, ct);
    }
}
