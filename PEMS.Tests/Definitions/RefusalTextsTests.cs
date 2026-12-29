using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1383: a refusal text shows values of the record, never one the reader may not read, and a check tells every broken rule at its field. Synthetic model.</summary>
public sealed class RefusalTextsTests
{
    private const string Ticket = """
        { "fields": [
            { "slug": "number", "type": "text", "maxLength": 20, "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } },
            { "slug": "hours", "type": "number", "title": { "fa": "ساعت", "en": "Hours" } },
            { "slug": "cost", "type": "number", "read": [ "Finance" ], "title": { "fa": "هزینه", "en": "Cost" } } ],
          "rules": [
            { "when": "values.hours < 0", "field": "hours", "message": { "fa": "{number}: ساعت {hours} منفی است.", "en": "{number}: {hours} hours are negative." } },
            { "when": "values.cost > 10", "field": "cost", "message": { "fa": "هزینه {cost} زیاد است.", "en": "The cost {cost} is too high{= values.cost > 100 ? ' by far' : ''}." } },
            { "when": "values.number == 'T-1'", "message": { "fa": "شماره گرفته شده است.", "en": "The number is taken." } } ] }
        """;

    private const string Flow = """
        { "slug": "ticket", "model": "ticket",
          "statuses": [ { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true }, { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [ { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "open" ], "to": "closed" } ] }
        """;

    private sealed class Reads(bool allowed) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allowed);
        public Task<bool> CanOpenAsync(string kind, string key, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allowed);
    }

    private static RecordModel Type() => ModelRecords.Parse("desk", "ticket", Ticket);
    private static readonly Dictionary<string, object?> Row = new(StringComparer.Ordinal) { ["number"] = "T-1", ["status"] = "closed", ["hours"] = -2, ["cost"] = 500 };

    private static ServiceProvider Services(bool reads, params string[] roles)
    {
        var store = new StubDefinitionStore(new PublishedDefinition(SlugKinds.Flow, "desk.ticket", "core", 1, Flow, ""), new PublishedDefinition(SlugKinds.Model, "desk.ticket", "core", 1, Ticket, "", """{ "en": "Ticket", "fa": "تیکت" }"""));
        return new ServiceCollection().AddSingleton<IDefinitionStore>(store).AddSingleton<IDefinitionAccess>(new Reads(reads)).AddSingleton<RecordModelRegistry>()
            .AddSingleton<ICurrentUserService>(new FakeCurrentUserService { Roles = roles }).BuildServiceProvider();
    }

    private static TranslatableText Text(string en, string? fa = null) => TranslatableText.Of(("en", en), ("fa", fa ?? en));
    private static async Task<string> En(bool reads, string text, params string[] roles)
        => (await RefusalTexts.FillAsync(Services(reads, roles), Type(), Text(text), new Dictionary<string, object?> { ["row"] = Row }, "row", default)).Texts["en"];

    [Fact]
    public async Task A_text_shows_values_of_the_record_and_a_status_by_its_title()
    {
        var told = await RefusalTexts.FillAsync(Services(true, "Desk"), Type(), Text("{number} is {row.status}; {= 0 - row.hours} hours; {unknown}", "{number}: {row.status}"), new Dictionary<string, object?> { ["row"] = Row }, "row", default);
        Assert.Equal(("T-1 is Closed; 2 hours; {unknown}", "T-1: بسته"), (told.Texts["en"], told.Texts["fa"]));
    }

    [Fact]
    public async Task A_value_the_reader_may_not_read_is_never_in_a_text()
    {
        const string text = "[{cost}][{row.cost}][{= row.cost > 100 ? 'much' : 'little'}][{number}]";
        Assert.Equal("[500][500][much][T-1]", await En(true, text, "Finance"));
        Assert.Equal("[][][][T-1]", await En(true, text, "Desk"));       // a field of another role
        Assert.Equal("[][][][]", await En(false, text, "Desk"));        // a user who may not read the model
        Assert.Equal("[][][][T-1]", await En(true, text));               // nobody is signed in
    }

    [Fact]
    public async Task Every_broken_rule_is_told_at_its_field()
    {
        await using var db = PemsDbContextFactory.CreateInMemory(nameof(Every_broken_rule_is_told_at_its_field));
        var broken = await RecordRules.CheckAsync(Services(true, "Desk"), db, Type(), Row, 7, "desk", default);
        var refused = RecordWrites.Refusal(JsonNode.Parse("""{ "map": { "Hours": "hours", "Cost": "cost" } }""")!.AsObject(), broken)!;
        Assert.Equal(["Hours", "Cost"], refused.FieldErrors!.Keys);
        Assert.Equal(("T-1: -2 hours are negative.", "The cost  is too high.", "The number is taken."), (refused.FieldErrors["Hours"].Texts["en"], refused.FieldErrors["Cost"].Texts["en"], refused.FormError!.Texts["en"]));
        Assert.Equal("The number is taken. | T-1: -2 hours are negative. | The cost  is too high.", refused.Reason!.Texts["en"]);
    }

    [Fact]
    public void Two_refusals_are_one_and_a_text_is_told_once()
    {
        var both = ActionOutcome.Both(ActionOutcome.Refused("a", Text("A")), ActionOutcome.RefusedAll([("a", Text("B")), ("a", Text("A")), (null, Text("C"))]))!;
        Assert.Equal(("A | B", "C"), (both.FieldErrors!["a"].Texts["en"], both.FormError!.Texts["en"]));
        Assert.Null(ActionOutcome.Both(null, null));
        Assert.Null(ActionOutcome.RefusedAll([]));
    }

    [Fact]
    public async Task A_step_from_a_wrong_status_names_the_status_and_where_it_is_taken_from()
    {
        var flow = ModelFlow.Parse("desk.ticket", Flow)!;
        var told = await flow.NotAvailableAsync(Services(true, "Desk"), Type(), "closed", ["close"], default);
        Assert.Equal("This step is not available at the status «Closed» of the record; it is taken from «Open».", told.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Contains("«بسته»", told.Texts["fa"]);
        Assert.Equal(RefusalTexts.NotAvailable, await flow.NotAvailableAsync(Services(false, "Desk"), Type(), "closed", ["close"], default));
        Assert.Equal(RefusalTexts.NotAvailable, await flow.NotAvailableAsync(Services(true, "Desk"), Type(), "closed", ["reopen"], default));
    }

    [Fact]
    public async Task A_row_that_is_gone_names_its_model()
    {
        var type = await Services(true).GetRequiredService<RecordModelRegistry>().GetAsync("desk.ticket", default);
        Assert.Equal(("Ticket: The record no longer exists.", "تیکت: رکورد دیگر وجود ندارد."), (type!.NotFound().FormError!.Texts["en"], type.NotFound().FormError!.Texts["fa"]));
    }

    [Theory]
    [InlineData("{row.number} {= values.a}", 0)]
    [InlineData("{line.number}", 1)]       // no such root
    [InlineData("{= row.}", 1)]            // no expression
    public void A_text_is_checked_when_the_definition_is_loaded(string text, int problems)
    {
        var errors = new List<DefinitionFieldError>();
        RefusalTexts.Check(new JsonObject { ["en"] = text, ["fa"] = "م" }, "/message", ["row", "values"], errors);
        Assert.Equal(problems, errors.Count);
        Assert.All(errors, e => Assert.Equal("/message", e.Pointer));
    }

    [Fact]
    public void A_value_that_does_not_fit_is_told_what_does()   // SCRUM-1516
    {
        var kind = new RecordField("kind", "text") { Closed = true, Choices = [new("open", "Open", "باز"), new("shut", "Closed", "بسته")] };
        Assert.IsType<EntityJson.NotConvertible>(RecordValues.Convert(kind, "other", null));
        Assert.Equal("open", RecordValues.Convert(kind, "open", null));
        Assert.Equal("other", RecordValues.Convert(kind with { Closed = false }, "other", null));
        Assert.Equal("other", RecordValues.ConvertHeld(kind, "other", null));   // what the row holds stays
        Assert.Contains("باز", RefusalTexts.NotFitting(kind, "other").Texts["fa"]);
        Assert.Equal("At most 5 characters.", RefusalTexts.NotFitting(new("note", "text", MaxLength: 5), "too long").Texts["en"]);
        Assert.Equal("Give a number between 1 and 9.", RefusalTexts.NotFitting(new("rate", "decimal", Min: 1, Max: 9), "12").Texts["en"]);
    }
}
