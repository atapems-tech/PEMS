using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PEMS.Application.Checks;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Initialization;

namespace PEMS.Persistence.Recovery;

public enum TrialState { Passed, Refused }

/// <summary>What a trial found. An older version of the program reads it, so a field keeps its name.</summary>
/// <param name="Checks">Each step with what was found: names of tables and columns, never a value.</param>
/// <param name="Tables">How many tables were compared, with <paramref name="Rows"/> rows.</param>
public sealed record TrialResult(TrialState State, IReadOnlyList<ServerCheck> Checks, int Tables = 0, long Rows = 0)
{
    /// <summary>What both sides changed and nobody chose yet, and the choices of the file that were applied.</summary>
    public IReadOnlyList<UpdateConflict>? Conflicts { get; init; }
    public IReadOnlyList<ConflictDecision>? Applied { get; init; }

    public static TrialResult Of(IReadOnlyList<ServerCheck> checks, int tables = 0, long rows = 0)
        => new(checks.Any(c => c.State is CheckState.Stop or CheckState.Open) ? TrialState.Refused : TrialState.Passed, checks, tables, rows);
}

/// <summary>What this version does to a database, in its steps.</summary>
/// <param name="Tables">Runs the pending migrations on the database of a connection string and returns the statements that ran.</param>
/// <param name="Content">Then installs the definitions there and tells what it found.</param>
/// <param name="Before">Then has the version before open the same database, and tells which one it is and why it could not. Null where there is none to ask.</param>
public sealed record TrialSteps(Func<string, CancellationToken, Task<IReadOnlyList<string>>> Tables, Func<CancellationToken, Task<IReadOnlyList<ServerCheck>>> Content,
    Func<CancellationToken, Task<(string Version, string? Why)>>? Before = null);

/// <summary>Tries an update on a copy of the database: a backup that was read back, restored into the trial database, looked through, brought to this version and
/// compared. The own database is only read. It goes on after a fault as far as it can, so one trial tells everything; an update that cannot be tried is
/// refused.</summary>
public sealed class UpdateTrial(BackupStore backups, int timeoutMinutes, ILogger<UpdateTrial> log)
{
    private const string Copy = "copy", Backup = "backup", Database = "database", Tables = "tables", Rows = "rows", Before = "before";

    /// <summary>The line of the definitions, which <see cref="TrialSteps.Content"/> writes.</summary>
    public const string Definitions = "definitions";

    /// <summary>The line that says whether there is a database to try in at all.</summary>
    public const string CopyKey = UpdateCheck.Group + "." + Copy;

    /// <summary>The line that says whether the way back loses nothing.</summary>
    public const string WayBackKey = UpdateCheck.Group + "." + Before;

    private static readonly string[] Steps = [Copy, Backup, Database, Tables, Rows, Definitions, Before];

    public async Task<TrialResult> RunAsync(TrialSteps steps, string? by, CancellationToken ct)
    {
        if (await backups.NoTrialAsync(ct) is { } refusal) return Stopped([], UpdateCheck.Stop(Copy, refusal), Copy);
        BackupInfo backup;
        try { backup = await backups.MakeAsync(BackupKind.BeforeUpdate, by, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No backup could be made, so the update cannot be tried.");
            return Stopped([UpdateCheck.Good(Copy)], UpdateCheck.Stop(Backup, ex.GetBaseException().Message), Backup);
        }
        var found = new List<ServerCheck> { UpdateCheck.Good(Copy), UpdateCheck.Good(Backup, backup.Id) };
        try { return await backups.OnTrialAsync(backup, copy => TryAsync(steps, copy, found, ct), ct); }
        catch (SqlException ex) when (DatabaseBackup.IsNoTrial(ex))
        {
            log.LogWarning(ex, "The update is refused: it cannot be tried in {Trial}.", backups.Trial);
            return Stopped([], UpdateCheck.Stop(Copy, PEMS.UI.Abstractions.DefaultTexts.Format("update.trial.none", backups.Trial)), Copy);
        }
    }

    /// <summary>Nothing after <paramref name="step"/> could be looked at.</summary>
    private static TrialResult Stopped(IEnumerable<ServerCheck> before, ServerCheck fault, string step)
        => TrialResult.Of([.. before, fault, .. Steps.SkipWhile(s => s != step).Skip(1).Select(s => UpdateCheck.Open(s, step))]);

    private async Task<TrialResult> TryAsync(TrialSteps steps, string copy, List<ServerCheck> found, CancellationToken ct)
    {
        found.Add(await DamageAsync(copy, ct) is { } damage ? UpdateCheck.Stop(Database, damage) : UpdateCheck.Good(Database));
        var before = await ReadAsync(copy, ct);
        var (tables, rows) = (before.Count, before.Values.Sum(t => t.Rows));
        IReadOnlyList<string> ran;
        try { ran = await steps.Tables(copy, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "The trial of the update stopped at the tables.");
            var stopped = Stopped(found, UpdateCheck.Stop(Tables, ex.GetBaseException().Message), Tables);
            return stopped with { Tables = tables, Rows = rows };
        }
        found.Add(UpdateCheck.Good(Tables));
        var now = ran.Count == 0 ? before : await ReadAsync(copy, ct);
        var lost = TableFingerprints.Lost(before, now, TableFingerprints.NamedIn(ran)).ToList();
        IReadOnlyList<ServerCheck> content;
        try
        {
            content = await steps.Content(ct);
            // the definitions write their own rows, so only what is gone counts here
            lost.AddRange(TableFingerprints.Lost(now, await ReadAsync(copy, ct), values: false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "The trial of the update stopped at the definitions.");
            content = [UpdateCheck.Stop(Definitions, ex.GetBaseException().Message)];
        }
        found.Add(lost.Count > 0 ? UpdateCheck.Stop(Rows, string.Join("; ", lost)) : UpdateCheck.Good(Rows, tables, rows));
        found.AddRange(content);
        if (steps.Before is { } open) found.Add(content.Any(c => c.State == CheckState.Stop) ? UpdateCheck.Open(Before, Definitions) : await WayBackAsync(open, copy, ct));
        return TrialResult.Of(found, tables, rows);
    }

    /// <summary>A way back that is not without loss does not stop the update: it is told, and then goes by the backup.</summary>
    private async Task<ServerCheck> WayBackAsync(Func<CancellationToken, Task<(string Version, string? Why)>> open, string copy, CancellationToken ct)
    {
        var full = await ReadAsync(copy, ct);
        var (version, why) = await open(ct);
        why ??= TableFingerprints.Lost(full, await ReadAsync(copy, ct), values: false) is { Count: > 0 } lost ? string.Join("; ", lost) : null;
        return why is null ? UpdateCheck.Good(Before, version) : UpdateCheck.Note(Before, version, why);
    }

    /// <summary>What SQL Server itself says of a damaged database; null when it is whole.</summary>
    private async Task<string?> DamageAsync(string copy, CancellationToken ct)
    {
        await using var connection = new SqlConnection(copy);
        await connection.OpenAsync(ct);
        await using var look = new SqlCommand("DBCC CHECKDB (0) WITH NO_INFOMSGS, ALL_ERRORMSGS", connection) { CommandTimeout = timeoutMinutes * 60 };
        try { await look.ExecuteNonQueryAsync(ct); }
        catch (SqlException ex) { return ex.Message; }
        return null;
    }

    private async Task<Dictionary<string, TableFingerprints.Table>> ReadAsync(string copy, CancellationToken ct)
    {
        await using var connection = new SqlConnection(copy);
        await connection.OpenAsync(ct);
        return await TableFingerprints.ReadAsync(connection, timeoutMinutes * 60, ct);
    }
}
