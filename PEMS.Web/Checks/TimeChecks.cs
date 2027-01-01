using PEMS.Application.Checks;

namespace PEMS.Web.Checks;

/// <summary>The clock and the time zone of this server, and how those of the database server agree with them.</summary>
public sealed class TimeChecks : IServerCheckGroup
{
    public string Group => "time";

    public async Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct)
    {
        var checks = new List<ServerCheck> { ServerCheck.Good(Group, "time.server", $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm}", TimeZoneInfo.Local.DisplayName) };
        if ((await input.DatabaseAsync(ct)).Facts is { } facts) checks.AddRange(Compare(facts.Here, facts.Now));
        return checks;
    }

    public IReadOnlyList<ServerCheck> Compare(DateTimeOffset here, DateTimeOffset database)
    {
        var apart = (long)(here - database).Duration().TotalSeconds;
        return
        [
            apart > 300 ? ServerCheck.Stop(Group, "time.clock", apart) : apart > 30 ? ServerCheck.Note(Group, "time.clock", apart) : ServerCheck.Good(Group, "time.clock"),
            here.Offset == database.Offset ? ServerCheck.Good(Group, "time.zone") : ServerCheck.Note(Group, "time.zone", $"{here:zzz}", $"{database:zzz}"),
        ];
    }
}
