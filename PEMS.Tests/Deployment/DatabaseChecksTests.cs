using PEMS.Application.Checks;
using PEMS.Persistence.Initialization;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-1581: what stops an install or an update before its first table, and what is only told.</summary>
public sealed class DatabaseChecksTests
{
    private static readonly DatabaseFacts Fine = new()
    {
        Database = "pems", Version = new Version(16, 0, 1000, 6), Edition = "Standard Edition (64-bit)", Login = "pems-login", Exists = true, MayOpen = true,
        Collation = DatabaseChecks.Collation, Compatibility = 160, MayCreateDatabase = true, MayRestore = true,
    };

    private static CheckState? State(DatabaseFacts facts, string key, bool backup = false)
        => DatabaseChecks.Of(facts, backup).SingleOrDefault(c => c.Key == "database." + key)?.State;

    [Fact]
    public void A_good_database_has_nothing_to_tell()
    {
        var checks = DatabaseChecks.Of(Fine, backup: true);
        Assert.All(checks, c => Assert.Equal(CheckState.Good, c.State));
        Assert.Null(ServerCheck.Refusal(checks));
    }

    [Fact]
    public void A_server_below_2019_is_refused_with_its_version_and_a_service_is_not()
    {
        var old = Fine with { Version = new Version(14, 0, 1, 1) };
        Assert.Contains("14.0.1.1", ServerCheck.Refusal(DatabaseChecks.Of(old, false)));
        Assert.Null(ServerCheck.Refusal(DatabaseChecks.Of(old with { IsService = true }, false)));
    }

    [Theory]
    [InlineData("SQL_Latin1_General_CP1_CI_AS", CheckState.Note)]
    [InlineData("Latin1_General_CS_AS", CheckState.Stop)]
    [InlineData("Latin1_General_BIN2", CheckState.Stop)]
    public void A_database_the_client_made_is_judged_by_its_collation(string collation, CheckState expected)
        => Assert.Equal(expected, State(Fine with { Collation = collation }, "collation"));

    [Fact]
    public void Each_missing_right_is_named_and_the_backup_right_only_when_a_backup_is_taken()
    {
        var facts = Fine with { MissingRights = ["CREATE TABLE", "ALTER ANY SCHEMA", DatabaseFacts.BackupRight] };
        var refusal = ServerCheck.Refusal(DatabaseChecks.Of(facts, backup: false));
        Assert.Contains("CREATE TABLE, ALTER ANY SCHEMA.", refusal);
        Assert.Equal(CheckState.Stop, State(Fine with { MissingRights = [DatabaseFacts.BackupRight] }, "rights", backup: true));
        Assert.Equal(CheckState.Good, State(Fine with { MissingRights = [DatabaseFacts.BackupRight] }, "rights"));
    }

    [Fact]
    public void A_database_that_is_missing_is_made_or_asked_for()
    {
        var missing = Fine with { Exists = false, MayOpen = false, Collation = null, Compatibility = null };
        Assert.Equal(CheckState.Good, State(missing, "create"));
        Assert.Equal(CheckState.Stop, State(missing with { MayCreateDatabase = false }, "create"));
        Assert.Equal(CheckState.Stop, State(missing with { Exists = true }, "place"));
    }

    [Fact]
    public void Limits_and_wide_rights_are_told_but_do_not_stop()
    {
        var facts = Fine with { IsExpress = true, OwnsServer = true, MayCreateDatabase = false };
        Assert.Equal([CheckState.Note, CheckState.Note, CheckState.Note], new[] { State(facts, "express"), State(facts, "login"), State(facts, "trial") }.Select(s => s!.Value));
        Assert.Equal(CheckState.Good, State(facts with { OwnsTrial = true }, "trial"));
        Assert.Equal(CheckState.Note, State(facts with { OwnsTrial = true, MayRestore = false }, "trial"));
        Assert.Equal((10, 50), (DatabaseChecks.ExpressLimitGb(facts), DatabaseChecks.ExpressLimitGb(facts with { Version = new Version(17, 0) })));
        Assert.Equal(CheckState.Stop, State(Fine with { Compatibility = 120 }, "compatibility"));
    }
}
