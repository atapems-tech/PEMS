using PEMS.Application.Checks;

namespace PEMS.Persistence.Initialization;

/// <summary>What the program needs of its database, judged from <see cref="DatabaseFacts"/>: before the first table, before every update, and on the page of the
/// checks.</summary>
public static class DatabaseChecks
{
    public const string Group = "database";

    /// <summary>SQL Server 2019.</summary>
    public const int LowestVersion = 15;

    /// <summary>The collation of a database the program makes: Persian letters in their order, English without regard to case.</summary>
    public const string Collation = "Persian_100_CI_AS";

    // below it a database does not know the functions the lists read with (OPENJSON)
    private const int LowestCompatibility = 130;

    /// <param name="backup">the program takes a backup before an update, which needs a right of its own.</param>
    public static IReadOnlyList<ServerCheck> Of(DatabaseFacts facts, bool backup)
    {
        if (IsTooOld(facts)) return [ServerCheck.Stop(Group, "database.version", facts.Edition, facts.Version)];
        var checks = new List<ServerCheck> { ServerCheck.Good(Group, "database.version", facts.Edition, facts.Version) };
        if (facts.IsExpress) checks.Add(ServerCheck.Note(Group, "database.express", facts.SizeMb, ExpressLimitGb(facts) * 1024));
        checks.Add(Place(facts));
        if (facts.MayOpen) checks.AddRange([Words(facts), Rights(facts, backup)]);
        if (facts.Compatibility < LowestCompatibility) checks.Add(ServerCheck.Stop(Group, "database.compatibility", facts.Compatibility, LowestCompatibility));
        checks.Add(facts.OwnsServer ? ServerCheck.Note(Group, "database.login", facts.Login) : ServerCheck.Good(Group, "database.login", facts.Login));
        if (facts.Exists)
            checks.Add(facts.MayRestore && (facts.OwnsTrial || facts.MayCreateDatabase) ? ServerCheck.Good(Group, "database.trial")
                : ServerCheck.Note(Group, "database.trial", facts.Login, facts.Database, DatabaseFacts.TrialOf(facts.Database)));
        return checks;
    }

    /// <summary>The largest database of the free edition: 50 GB from SQL Server 2025, 10 GB before (docs/deployment/INSTALL_GUIDE.md).</summary>
    public static int ExpressLimitGb(DatabaseFacts facts) => facts.Version.Major >= 17 ? 50 : 10;

    public static bool IsTooOld(DatabaseFacts facts) => !facts.IsService && facts.Version.Major < LowestVersion;

    private static ServerCheck Place(DatabaseFacts facts) => facts switch
    {
        { MayOpen: true } => ServerCheck.Good(Group, "database.place", facts.Database),
        { Exists: true } => ServerCheck.Stop(Group, "database.place", facts.Database, facts.Login),
        { MayCreateDatabase: true } => ServerCheck.Good(Group, "database.create", facts.Database, Collation),
        _ => ServerCheck.Stop(Group, "database.create", facts.Database, Collation),
    };

    /// <summary>A comparison that regards case would take "Admin" and "admin" for two names; another order of the letters only sorts Persian differently.</summary>
    private static ServerCheck Words(DatabaseFacts facts)
    {
        var name = facts.Collation ?? "";
        if (!name.Contains("_CI_", StringComparison.OrdinalIgnoreCase)) return ServerCheck.Stop(Group, "database.collation", name, Collation);
        return name.StartsWith("Persian_", StringComparison.OrdinalIgnoreCase) ? ServerCheck.Good(Group, "database.collation", name)
            : ServerCheck.Note(Group, "database.collation", name, Collation);
    }

    private static ServerCheck Rights(DatabaseFacts facts, bool backup)
    {
        var missing = facts.MissingRights.Where(r => backup || r != DatabaseFacts.BackupRight).ToList();
        return missing.Count == 0 ? ServerCheck.Good(Group, "database.rights", facts.Database)
            : ServerCheck.Stop(Group, "database.rights", facts.Database, facts.Login, string.Join(", ", missing));
    }
}
