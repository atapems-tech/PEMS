using PEMS.Application.Checks;
using PEMS.Persistence.Initialization;
using PEMS.Web.Configuration;
using PEMS.Web.Installing;

namespace PEMS.Web.Checks;

/// <summary>The database server: whether it answers, what <see cref="DatabaseChecks"/> asks of it, and the space for two copies of the database (one of an
/// update that is tried first, one of the backup), and whether another installation works with it.</summary>
public sealed class DatabaseServerChecks : IServerCheckGroup
{
    private const long SmallestMb = 1024;

    public string Group => DatabaseChecks.Group;

    public async Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct)
    {
        var (facts, reason) = await input.DatabaseAsync(ct);
        if (facts is null) return [reason is null ? ServerCheck.Stop(Group, "database.setting") : ServerCheck.Stop(Group, "database.answer", reason)];
        bool.TryParse(input.Settings["Database:BackupBeforeUpdate"], out var backup);
        var others = await Running(input.Settings).OthersAsync(ct);
        return [.. DatabaseChecks.Of(facts, backup), Space(facts, Environment.MachineName), .. others.Count == 0 ? [] : new[] { Others(others) }];
    }

    /// <summary>The servers at work on the database these settings name.</summary>
    public static RunningServers Running(IConfiguration settings) => new(settings.GetConnectionString(DatabaseStart.Connection) ?? "",
        $"{Environment.MachineName}/{settings[Installation.InstanceVariable] ?? InstallAnswers.DefaultInstance}");

    public static ServerCheck Others(IReadOnlyList<string> names) => ServerCheck.Note(DatabaseChecks.Group, "database.others", string.Join(", ", names));

    /// <summary>The space can be read only when the database lies on this machine.</summary>
    public ServerCheck Space(DatabaseFacts facts, string machine)
    {
        var needed = Math.Max(2 * facts.SizeMb, SmallestMb);
        return facts.DataPath is { Length: > 0 } path && facts.Machine.Equals(machine, StringComparison.OrdinalIgnoreCase)
            ? MachineChecks.Space(Group, "space.database", path, MachineChecks.FreeMb(path), needed)
            : ServerCheck.Note(Group, "space.unread", facts.Machine, needed);
    }
}
