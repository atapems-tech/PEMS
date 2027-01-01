using Microsoft.Data.SqlClient;
using PEMS.Application.Checks;
using PEMS.Persistence.Initialization;
using PEMS.Web.Configuration;

namespace PEMS.Web.Checks;

/// <summary>What is checked: the settings of this installation, or the answers of an installer for one that is not there yet.</summary>
/// <param name="listening">the addresses the program itself answers at now; null when it does not run.</param>
public sealed class CheckInput(IConfiguration settings, IReadOnlyCollection<string>? listening = null)
{
    private Task<(DatabaseFacts? Facts, string? Reason)>? _database;

    public IConfiguration Settings => settings;
    public IReadOnlyCollection<string>? Listening => listening;

    /// <summary>Read once for all groups: the facts, or the reason of the server why there are none; neither when no database is set.</summary>
    public Task<(DatabaseFacts? Facts, string? Reason)> DatabaseAsync(CancellationToken ct) => _database ??= ReadAsync(ct);

    private async Task<(DatabaseFacts?, string?)> ReadAsync(CancellationToken ct)
    {
        if (settings.GetConnectionString(DatabaseStart.Connection) is not { Length: > 0 } connection) return (null, null);
        try { return (await DatabaseFacts.ReadAsync(connection, ct), null); }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException) { return (null, ex.Message); }
    }
}

/// <summary>The checks of one thing a server has. They only look: nothing is made, changed or sent.</summary>
public interface IServerCheckGroup
{
    string Group { get; }
    Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct);
}

/// <summary>Every check of a server, in the order of the page.</summary>
public static class ServerChecks
{
    public static readonly IReadOnlyList<IServerCheckGroup> Groups =
        [new MachineChecks(), new DatabaseServerChecks(), new FolderChecks(), new NetworkChecks(), new TimeChecks(), new OptionalChecks()];

    /// <summary>A group that fails becomes a line of its own, and the others still tell what they found.</summary>
    public static async Task<IReadOnlyList<ServerCheck>> RunAsync(CheckInput input, CancellationToken ct = default, IReadOnlyList<IServerCheckGroup>? groups = null)
    {
        var found = new List<ServerCheck>();
        foreach (var group in groups ?? Groups)
            try { found.AddRange(await group.CheckAsync(input, ct)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { found.Add(ServerCheck.Stop(group.Group, "unread", ex.GetBaseException().Message)); }
        return found;
    }
}
