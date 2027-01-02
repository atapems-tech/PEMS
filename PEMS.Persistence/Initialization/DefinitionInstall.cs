using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Persistence.Context;
using PEMS.Shared.Configuration;

namespace PEMS.Persistence.Initialization;

/// <summary>What a part of the install did: a few words for the report, and what it could not do (<see cref="InstallNote"/> tells which of it is only a
/// note).</summary>
public sealed record InstallPartResult(string? Applied, IReadOnlyList<string> Problems)
{
    public static InstallPartResult Done(string? applied = null) => new(applied, []);
}

/// <summary>One part of the install, in the order of registration. A part is idempotent and only adds or updates what is the product's: a run that stopped
/// is repeated as a whole.</summary>
public sealed record InstallPart(string Name, Func<IServiceProvider, CancellationToken, Task<InstallPartResult>> RunAsync);

/// <summary>A line a part reports about something of the customer that stays as it is (a row, a list, a column). Running the part again gives the same line,
/// so a note never keeps an install open; every other line is a problem, and the next run tries again.</summary>
public static class InstallNote
{
    private const string Mark = "Kept: ";

    public static string Kept(string text) => Mark + text;
    public static bool Is(string line) => line.StartsWith(Mark, StringComparison.Ordinal);
}

/// <summary>Everything the shipped definitions bring into the database, as one recorded step: the definitions, and
/// the tables, roles, permissions, lists, workflows, help and menus that follow from them. The start, the database update page and an install or update
/// package all run it through <see cref="Services.DatabaseUpdateService"/>. The record (<see cref="InstallRecord"/>) holds the hash of the content (<see
/// cref="InstallContent"/>). It is written before the work and closed after it: the same content is one query and nothing else; a run that stopped, or told a
/// problem, is taken up by the next one. A first install, told by a database without any account (they are made after it), does not go on with a problem: it
/// throws, so nobody works in half a system; an update tells it and goes on. One instance at a time (<see cref="StartLock"/>): the one that waited finds the
/// record of the other.</summary>
public sealed class DefinitionInstall(IServiceScopeFactory scopes,
    IEnumerable<InstallPart> parts, InstallContent content, StartLockOptions wait, ILogger<DefinitionInstall> log,
    Application.Definitions.ShipDecisions? decisions = null)
{
    /// <summary>The version this program installs.</summary>
    public ProductBuild? Build => content.Build;

    /// <summary>The names of its migration files of the definitions.</summary>
    public IReadOnlyList<string> Migrations => content.Migrations;

    public const string Unchanged = "The definitions of this version are installed.";

    /// <summary>Installs the content of this version when it is not installed; returns what it did, for the report. Throws when a part throws: the record
    /// stays open.</summary>
    public async Task<string> RunAsync(string? actor, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (await InstallRecord.IsInstalledAsync(db, content.Hash, ct)) return Unchanged;
        await using var one = await StartLock.AcquireAsync(db, wait, log, ct);
        db.ChangeTracker.Clear();   // read again: the instance this one waited for may have written it
        if (await InstallRecord.IsInstalledAsync(db, content.Hash, ct)) return Unchanged;

        var first = !await db.Users.AnyAsync(ct);
        var record = await InstallRecord.OpenAsync(db, content.Hash, content.Build?.Version.ToString(), actor ?? "system", ct);
        var report = new StartReport(log, name: "Install");
        List<string> lines;
        try
        {
            lines = await RunPartsAsync(report, ct);
            if (decisions?.Refusal() is { } refusal) throw new InvalidOperationException(refusal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await InstallRecord.CloseAsync(db, record, false, report.Stopped(ex.GetBaseException().Message), ct);
            throw;
        }
        var problems = lines.Where(l => !InstallNote.Is(l)).ToList();
        if (problems.Count > 0)
            log.LogWarning("Install: {Count} problem(s), these parts were NOT updated and the next start tries again: {Problems}", problems.Count,
            string.Join(" | ", problems));
        var summary = Told(problems, lines.Count - problems.Count) + report.Summary();
        await InstallRecord.CloseAsync(db, record, problems.Count == 0, summary, ct);
        return first && problems.Count > 0 ? throw new InvalidOperationException("The first install is not complete. " + summary) : summary;
    }

    private async Task<List<string>> RunPartsAsync(StartReport report, CancellationToken ct)
    {
        var lines = new List<string>();
        foreach (var part in parts)
            await report.RunAsync(part.Name, async () =>
            {
                using var own = scopes.CreateScope();
                var done = await part.RunAsync(own.ServiceProvider, ct);
                lines.AddRange(done.Problems);
                return done.Applied;
            });
        return lines.Distinct(StringComparer.Ordinal).ToList();
    }

    private static string Told(IReadOnlyList<string> problems, int notes)
        => (problems.Count == 0 ? "" : $"{problems.Count} problem(s): {string.Join(" | ", problems.Take(3))}. ")
            + (notes == 0 ? "" : $"{notes} thing(s) of the customer kept. ");
}
