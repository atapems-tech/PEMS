using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Recovery;

/// <summary>NotTried: the login may not make a second database, or the server has no room for it; nothing is known then.</summary>
public enum TrialState { Passed, Refused, NotTried }

/// <summary>What a trial found. An older version of the program reads it, so a field keeps its name.</summary>
/// <param name="Lines">Each loss, or the words of the program that stopped; names of tables and columns, never a value.</param>
/// <param name="Tables">How many tables were compared, with <paramref name="Rows"/> rows.</param>
public sealed record TrialResult(TrialState State, TranslatableText Told, IReadOnlyList<string> Lines, int Tables = 0, long Rows = 0);

/// <summary>What this version does to a database, in its two steps.</summary>
/// <param name="Tables">Runs the pending migrations on the database of a connection string and returns the statements that ran.</param>
/// <param name="Content">Then installs the definitions there; what went wrong, null when nothing did.</param>
public sealed record TrialSteps(Func<string, CancellationToken, Task<IReadOnlyList<string>>> Tables, Func<CancellationToken, Task<string?>> Content);

/// <summary>Tries an update on a copy of the database: a backup that was read back, restored beside the own one, brought to this version and compared. The own
/// database is only read. The copy is dropped; one that a cut left behind goes at the next trial, known by its name.</summary>
public sealed class UpdateTrial(BackupStore backups, string connectionString, int timeoutMinutes, ILogger<UpdateTrial> log)
{
    // no right to make a database; no room on the drive of the server, as RESTORE and as Windows say it
    private static readonly int[] NoCopy = [262, 3110, 3257, 1105, 5149];

    public async Task<TrialResult> RunAsync(TrialSteps steps, string? by, CancellationToken ct)
    {
        await DropCopiesAsync(ct);
        var backup = await backups.MakeAsync(BackupKind.BeforeUpdate, by, ct);
        try
        {
            var copy = await backups.RestoreCopyAsync(backup, ct);
            return await TryAsync(steps, new SqlConnectionStringBuilder(connectionString) { InitialCatalog = copy }.ConnectionString, ct);
        }
        catch (SqlException ex) when (ex.Errors.Cast<SqlError>().Any(e => NoCopy.Contains(e.Number)))
        {
            log.LogWarning(ex, "The update is not tried: no copy of the database can be made.");
            return new(TrialState.NotTried, DefaultTexts.Text("update.trial.notTried"), [ex.Message]);
        }
        finally { await DropCopiesAsync(CancellationToken.None); }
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

    /// <summary>Drops every copy of this database, also one whose restore was cut in the middle. One that stays takes room but stops nothing.</summary>
    private async Task DropCopiesAsync(CancellationToken ct)
    {
        // the names RestoreCopyAsync gives: the own one, the mark and eight digits
        var left = await ExecuteAsync(connectionString, """
            SELECT STRING_AGG(CONVERT(nvarchar(max), [name]), N'|') FROM sys.databases
              WHERE LEFT([name], LEN(DB_NAME()) + 7) = DB_NAME() + N'_trial_' AND LEN([name]) = LEN(DB_NAME()) + 15 AND RIGHT([name], 8) NOT LIKE N'%[^0-9a-f]%'
            """, ct);
        foreach (var name in left?.Split('|') ?? [])
            try { await backups.DropCopyAsync(name, ct); }
            catch (SqlException ex) { log.LogWarning(ex, "The copy {Name} of a trial could not be dropped; the next trial tries it again.", name); }
    }

    private async Task<string?> ExecuteAsync(string connection, string sql, CancellationToken ct)
    {
        await using var open = new SqlConnection(connection);
        await open.OpenAsync(ct);
        await using var command = new SqlCommand(sql, open) { CommandTimeout = timeoutMinutes * 60 };
        return await command.ExecuteScalarAsync(ct) as string;
    }
}
