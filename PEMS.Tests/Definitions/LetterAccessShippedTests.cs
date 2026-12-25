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
    private static (string? Rows, RecordType Type) Letters(params string[] permissions)
    {
        using var db = PemsDbContextFactory.CreateInMemory("letter-access-" + Guid.NewGuid());
        var plain = ModelRecords.Parse("correspondence", "letter", ShippedDefinitions.Payload("model", "correspondence.letter"));
        Assert.Empty(ModelAdoptions.Register(plain, EntityCatalog.Default(), db.Model));   // the columns of the adopted table, as at start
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
        Assert.Null(Letters("Correspondence.Approve").Rows);   // an approver reads every letter, as before
    }

    [Fact]
    public void A_reminder_is_made_only_on_a_letter_the_user_finds()
    {
        var steps = ShippedDefinitions.Payload("action", "cartable-reminder-add")["parameters"]!["steps"]!.AsArray();
        var letter = steps[0]!["parameters"]!.AsObject();
        Assert.Equal(("record.read", "correspondence.letter"), ((string?)steps[0]!["handler"], (string?)letter["recordType"]));
        Assert.Null(letter["permission"]);   // a named permission would read a letter the user may not see
        Assert.Null(letter["allRows"]);
        Assert.Equal("record.create", (string?)steps[1]!["handler"]);   // the read comes first: refused there, nothing is written
    }

    [Fact]
    public void The_model_offers_no_export_and_no_change_of_its_own()
        => Assert.Equal(["create", "delete", "edit", "export", "read", "toggle", "transition"], ShippedDefinitions.ContainerPayload("model", "correspondence.letter")["access"]!["derivedOff"]!.AsArray().Select(v => (string)v!).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("mr-letters", "MaterialRequisition.View", "related-mr")]
    [InlineData("vdr-letters", "VDR.View", "related-document")]
    public void A_list_of_another_module_reads_the_related_letters_under_its_own_permission(string source, string permission, string link)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        var parameters = payload["parameters"]!.AsObject();
        Assert.Equal((permission, permission, "param:id"), ((string?)payload["permission"], (string?)parameters["permission"], (string?)parameters["where"]![link]));
        Assert.True((bool)parameters["where"]!["is-active"]!);   // SCRUM-1367: a deactivated letter is not listed, as before
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(parameters));
    }

    private sealed class Holds(string held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || permission == held);
    }

    [Fact]
    public async Task A_reader_of_requisitions_sees_the_related_letters_without_the_letter_right()   // SCRUM-1367, owner 2026-12-24: as before
    {
        var asked = (string?)ShippedDefinitions.Payload("data-source", "mr-letters")["parameters"]!["permission"];
        async Task<RecordType?> As(string held, string? permission)
            => await RecordAccess.ReaderAsync(new ServiceCollection().AddSingleton<IDefinitionAccess>(new Holds(held)).BuildServiceProvider(), Letters().Type, permission, ["DisciplineEngineer"], default);

        Assert.Null(RecordRowAccess.Condition((await As("MaterialRequisition.View", asked))!, ["DisciplineEngineer"], "sara", _ => "@p"));   // every related letter
        Assert.Null(await As("Correspondence.View", asked));   // the list asks the requisition right only
        Assert.NotNull(RecordRowAccess.Condition((await As("MaterialRequisition.View", null))!, ["DisciplineEngineer"], "sara", _ => "@p"));   // the letter pages keep their own rules
    }
}
