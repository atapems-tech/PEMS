using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1080: who reads the letter model. Everybody may ask it (a step that reads the letter a reminder is made for runs for a normal user), and the row rules decide which letters he finds: his own,
/// and with Correspondence.View the ones a letter page shows him. So a reminder can be made on a letter the user may see and on no other. A list of another module names its own permission.
/// </summary>
public sealed class LetterAccessShippedTests
{
    private sealed class NoRights : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null);
    }

    /// <summary>The rows a user with the permissions finds, as SQL; null = every row.</summary>
    private static (string? Rows, RecordModel Type) Letters(params string[] permissions)
    {
        using var db = PemsDbContextFactory.CreateInMemory("letter-access-" + Guid.NewGuid());
        var plain = ModelRecords.Parse("correspondence", "letter", ShippedDefinitions.Payload("model", "correspondence.letter"));
        Assert.Empty(ModelAdoptions.Register(plain, db.Model));   // the columns of the adopted table, as at start
        var type = plain with { RowBound = new RowAccessBound(new HashSet<string>(permissions, StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>()) };
        return (RecordRowAccess.Condition(type, ["Engineer"], "sara", _ => "@p"), type);
    }

    [Fact]
    public async Task A_normal_user_may_ask_the_letter_model()
    {
        var services = new ServiceCollection().AddSingleton<IDefinitionAccess, NoRights>().BuildServiceProvider();
        Assert.True(await RecordAccess.CanReadAsync(services, Letters().Type, ["Engineer"], default));
    }

    [Fact]
    public void He_finds_his_own_letters_and_with_the_view_right_the_open_ones_never_every_letter()
    {
        var (without, type) = Letters();
        var (with, _) = Letters("Correspondence.View");
        string own = RecordSql.Column(type, "registered-by"), level = RecordSql.Column(type, "confidentiality"), status = RecordSql.Column(type, "status");
        Assert.Contains(own, without);
        Assert.DoesNotContain(level, without);   // without the right: his own letters only
        Assert.Contains(own, with);
        Assert.Contains(level, with);            // with it: the levels every reader may see, and only after sending
        Assert.Contains(status, with);
        Assert.Null(Letters("Correspondence.Approve").Rows);   // an approver reads every letter
    }

    private sealed class ReaderMayView : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || permission == "Correspondence.View" && roles.Contains("Reader"));
    }

    /// <summary>SCRUM-1469: the rules a person made run on the letters that person may read, by the roles the account holds, and on no other.</summary>
    [Fact]
    public async Task The_rules_of_a_person_run_on_the_letters_the_person_finds()
    {
        using var db = PemsDbContextFactory.CreateInMemory("letter-rules-" + Guid.NewGuid());
        var role = new PEMS.Persistence.Identity.ApplicationRole { Name = "Reader", NormalizedName = "READER" };
        db.Roles.Add(role);
        await db.SaveChangesAsync();
        db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = 7, RoleId = role.Id });
        await db.SaveChangesAsync();
        var services = new ServiceCollection().AddSingleton<IDefinitionAccess, ReaderMayView>().AddSingleton<IDefinitionStore>(ShippedFiles.Store)
            .AddSingleton<RecordModelRegistry>().AddSingleton(db).BuildServiceProvider();
        var letter = Letters().Type with { RowBound = null };
        async Task<string> Seen(int person)
            => (await RecordPersonalRules.SeenSqlAsync(services, letter, 3, "sara", await FlowUser.RolesAsync(db, person, default), [], default))!;

        var level = RecordSql.Column(letter, "confidentiality");       // stands in the rules of the view right, as the receivers do
        Assert.Contains(level, await Seen(7));
        Assert.DoesNotContain(level, await Seen(8));                   // without the right: the own letters only
        Assert.All([await Seen(7), await Seen(8)], sql => Assert.Contains(RecordSql.Column(letter, "registered-by"), sql));
    }

    [Fact]
    public void A_reminder_is_made_only_on_a_letter_the_user_finds()
    {
        var steps = ShippedDefinitions.Payload("action", "cartable-reminder-add")["parameters"]!["steps"]!.AsArray();
        var letter = steps[0]!["parameters"]!.AsObject();
        Assert.Equal(("record.read", "correspondence.letter"), ((string?)steps[0]!["handler"], (string?)letter["model"]));
        Assert.Null(letter["permission"]);   // a named permission would read a letter the user may not see
        Assert.Null(letter["allRows"]);
        Assert.Equal("record.create", (string?)steps[1]!["handler"]);   // the read comes first: refused there, nothing is written
    }

    [Fact]
    public void The_model_offers_no_export_and_no_change_of_its_own()
        => Assert.Equal(["create", "delete", "edit", "export", "read", "toggle", "transition"], ModelDerivedOff.Of(ShippedDefinitions.ContainerPayload("model", "correspondence.letter")["access"]!.AsObject()).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("mr-letters", "MaterialRequisition.View", "related-mr")]
    [InlineData("vdr-letters", "VDR.View", "related-document")]
    public void A_list_of_another_module_reads_the_related_letters_under_its_own_permission(string source, string permission, string link)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        var parameters = payload["parameters"]!.AsObject();
        Assert.Equal((permission, permission, "param:id"), ((string?)payload["permission"], (string?)parameters["permission"], (string?)parameters["where"]![link]));
        Assert.True((bool)parameters["where"]!["is-active"]!);   // SCRUM-1367: a deactivated letter is not listed
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(parameters));
    }

    private sealed class Holds(string held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || permission == held);
    }

    [Fact]
    public async Task A_reader_of_requisitions_sees_the_related_letters_without_the_letter_right()   // SCRUM-1367
    {
        var asked = (string?)ShippedDefinitions.Payload("data-source", "mr-letters")["parameters"]!["permission"];
        async Task<RecordModel?> As(string held, string? permission)
            => await RecordAccess.ReaderAsync(new ServiceCollection().AddSingleton<IDefinitionAccess>(new Holds(held)).BuildServiceProvider(), Letters().Type, permission, ["DisciplineEngineer"], default);

        Assert.Null(RecordRowAccess.Condition((await As("MaterialRequisition.View", asked))!, ["DisciplineEngineer"], "sara", _ => "@p"));   // every related letter
        Assert.Null(await As("Correspondence.View", asked));   // the list asks the requisition right only
        Assert.NotNull(RecordRowAccess.Condition((await As("MaterialRequisition.View", null))!, ["DisciplineEngineer"], "sara", _ => "@p"));   // the letter pages keep their own rules
    }
}
