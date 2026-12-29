using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1419: a condition as rows and back, and the sentences a publish and an effect are told in.</summary>
public sealed class ConditionRowsTests
{
    private static string? TypeOf(string field) => field switch { "amount" => "decimal", "urgent" => "bool", "due-date" => "date", "status" => "status", "note" => "text", _ => null };

    private static string? RoundTrip(string expression) => ConditionRows.Read(expression) is { } rows ? ConditionRows.Write(rows, TypeOf) : null;

    [Theory]
    [InlineData("record.amount > 1000", "record.amount > 1000")]
    [InlineData("record.amount >= 10 and record.status == 'open'", "record.amount >= 10 && record.status == 'open'")]
    [InlineData("record.urgent == true || isEmpty(record.note)", "record.urgent == true || isEmpty(record.note)")]
    [InlineData("!isEmpty(record['due-date'])", "!isEmpty(record['due-date'])")]
    public void A_condition_of_simple_comparisons_is_rows_and_comes_back_the_same(string written, string expected) => Assert.Equal(expected, RoundTrip(written));

    [Theory]
    [InlineData("record.amount > 1000 && record.urgent == true || isEmpty(record.note)")]   // and and or together
    [InlineData("record.amount > record.limit")]
    [InlineData("user.name == 'x'")]
    [InlineData("len(record.note) > 3")]
    [InlineData("record.note == 'a|b'")]                                                    // a line could not hold it
    [InlineData("record.amount >")]
    public void Anything_else_stays_the_text_it_is(string written) => Assert.Null(ConditionRows.Read(written));

    [Fact]
    public void No_condition_is_no_rows()
    {
        Assert.Empty(ConditionRows.Read("  ")!.Rows);
        Assert.Null(ConditionRows.Write(new(false, []), TypeOf));
        Assert.Empty(ConditionRows.FromLines(" |  | \n"));
    }

    [Fact]
    public void Rows_are_lines_of_field_operator_and_value()
    {
        var rows = ConditionRows.FromLines("amount | more | 10\nnote | filled | ");
        Assert.Equal([new ConditionRow("amount", "more", "10"), new ConditionRow("note", "filled", "")], rows);
        Assert.Equal(rows, ConditionRows.FromLines(ConditionRows.ToLines(rows)));
        Assert.Equal("record.amount > 10 || !isEmpty(record.note)", ConditionRows.Write(new(true, rows), TypeOf));
    }

    [Theory]
    [InlineData("gone | is | 1", "'gone'")]
    [InlineData("amount | more | much", "number")]
    [InlineData("urgent | is | yes", "true or false")]
    [InlineData("amount |  | 5", "amount")]
    [InlineData("note | is | ", "note")]
    public void A_row_that_does_not_fit_its_field_is_told_by_name(string line, string told)
        => Assert.Contains(told, Assert.Throws<FormatException>(() => ConditionRows.Write(new(false, ConditionRows.FromLines(line)), TypeOf)).Message);

    [Fact]
    public void A_quote_in_a_value_stays_a_value()
    {
        var written = ConditionRows.Write(new(false, [new("note", "is", @"it's \ here")]), TypeOf);
        Assert.Equal([new ConditionRow("note", "is", @"it's \ here")], ConditionRows.Read(written)!.Rows);
    }

    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static readonly JsonObject Before = Json("""
        { "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" } }, { "slug": "old", "title": { "en": "Old", "fa": "کهنه" } } ],
          "transitions": [ { "slug": "send", "title": { "en": "Send", "fa": "ارسال" }, "to": "old" } ], "access": { "read": [ "A" ] } }
        """);

    private static readonly JsonObject After = Json("""
        { "statuses": [ { "slug": "review", "title": { "en": "In review", "fa": "در بررسی" } }, { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" } } ],
          "transitions": [ { "slug": "send", "title": { "en": "Send", "fa": "ارسال" }, "to": "review", "roles": [ "A" ] } ], "access": { "read": [ "B" ] } }
        """);

    [Fact]
    public void A_publish_is_told_in_sentences_with_the_names_people_see()
    {
        var changes = DefinitionChanges.Of(Before, After, "en");
        Assert.Equal(["Status \"In review\" is new.", "Status \"Old\" is removed.", "Step \"Send\" changed: where it leads, who may do it.", "The access changed."], changes.Select(c => c.Text));
        Assert.Contains("وضعیت «در بررسی» تازه است.", DefinitionChanges.Of(Before, After, "fa-IR").Select(c => c.Text));
        Assert.Empty(DefinitionChanges.Of(Before, (JsonObject)Before.DeepClone(), "en"));
        Assert.Equal(3, DefinitionChanges.Of(null, Before, "en").Count(c => c.Kind == "added"));
    }

    [Fact]
    public void A_new_order_alone_is_one_change()
    {
        var turned = (JsonObject)Before.DeepClone();
        var statuses = (JsonArray)turned["statuses"]!;
        var first = statuses[0];
        statuses.RemoveAt(0);
        statuses.Add(first);
        Assert.Equal("moved", Assert.Single(DefinitionChanges.Of(Before, turned, "en")).Kind);
    }

    [Fact]
    public void An_effect_is_a_sentence_with_the_names_of_the_fields()
    {
        var words = new EffectWords(Json("""{ "fields": [ { "slug": "closed-on", "title": { "en": "Closed on", "fa": "تاریخ بستن" } } ] }"""), "en");
        Assert.Equal("Sets \"Closed on\" to the present time.", words.Of(Json("""{ "kind": "set-field", "field": "closed-on", "value": "now()" }""")));
        Assert.Equal("Tells Buyer, Manager, only under its condition.", words.Of(Json("""{ "kind": "notify", "roles": [ "Buyer", "Manager" ], "when": "record.amount > 1" }""")));
        Assert.Equal("Runs something-else.", words.Of(Json("""{ "kind": "something-else" }""")));
    }
}
