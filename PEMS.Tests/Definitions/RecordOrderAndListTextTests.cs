using System.Text.Json.Nodes;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1067, SCRUM-1070: small generic inputs of the record parts: orderBy (the order by an expression), the composed texts of a list count, the shipped files a reference list is seeded from, the
/// statuses of a flow and the lines of an actor resolution as grid rows, and the text function alphanumeric. Pure; synthetic slugs only.
/// </summary>
public sealed class RecordOrderAndListTextTests
{
    private static RecordType Type() => ModelRecords.Parse("shop", "order", """
        { "fields": [
            { "slug": "number", "type": "text", "maxLength": 40, "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "urgent", "type": "bool", "title": { "fa": "فوری", "en": "Urgent" } },
            { "slug": "cost", "type": "decimal", "title": { "fa": "هزینه", "en": "Cost" } } ] }
        """);

    private static List<string> OrderErrors(string json)
    {
        var errors = new List<DefinitionFieldError>();
        RecordOrderBy.Check((JsonObject)JsonNode.Parse(json)!, errors);
        return errors.Select(e => e.Pointer).ToList();
    }

    [Theory]
    [InlineData("""{ "orderBy": [ { "expression": "row.urgent", "desc": true }, { "expression": "row.cost" } ] }""", null)]
    [InlineData("""{ "sort": ["number"] }""", null)]
    [InlineData("""{ "orderBy": [] }""", "/orderBy")]
    [InlineData("""{ "orderBy": [ { "expression": "row.cost" } ], "limit": 5 }""", null)]   // SCRUM-1385: the rows kept are the first of this order
    [InlineData("""{ "orderBy": [ { "desc": true } ] }""", "/orderBy/0/expression")]
    [InlineData("""{ "orderBy": [ { "expression": "row.cost +" } ] }""", "/orderBy/0/expression")]
    [InlineData("""{ "orderBy": [ { "expression": "row.cost", "desc": "yes" } ] }""", "/orderBy/0/desc")]
    [InlineData("""{ "orderBy": [ { "expression": "row.cost", "down": true } ] }""", "/orderBy/0/down")]
    public void The_entries_of_orderBy_are_checked(string json, string? pointer)
        => Assert.Equal(pointer is null ? [] : [pointer], OrderErrors(json));

    [Fact]
    public void The_order_is_worked_out_in_the_database_and_never_shows_a_hidden_field()
    {
        const string order = """[ { "expression": "row.urgent == true", "desc": true }, { "expression": "row.cost" } ]""";
        var parts = RecordOrderBy.Sql(Type(), order, new HashSet<string>());
        Assert.Equal(2, parts.Count);
        Assert.StartsWith("(CASE WHEN", parts[0]);
        Assert.EndsWith(" DESC", parts[0]);
        Assert.EndsWith(" ASC", parts[1]);
        Assert.Single(RecordOrderBy.Sql(Type(), order, new HashSet<string> { "cost" }));
        Assert.Throws<GridQueryException>(() => RecordOrderBy.Sql(Type(), """[ { "expression": "row.missing" } ]""", new HashSet<string>()));
    }

    [Fact]
    public void A_bracketed_part_of_a_list_text_shows_only_with_a_value()
    {
        var parameters = new List<object?>();
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1); }
        var sql = RecordListTexts.Sql(Type(), "{number}[ ({cost})]", Param);
        Assert.Contains("CASE WHEN CONCAT(", sql);
        Assert.Contains("ELSE CONCAT(", sql);
        Assert.Equal(new object?[] { " (", ")" }, parameters);   // the fixed parts are parameters, never SQL text
        Assert.Null(RecordListTexts.Unknown(Type(), "{number}[ ({cost})]"));
        Assert.Equal("{missing}", RecordListTexts.Unknown(Type(), "{number} {missing}"));
        List<string> Errors(string count) { var errors = new List<DefinitionFieldError>(); RecordListTexts.Check((JsonObject)JsonNode.Parse(count)!, "/counts/0", errors); return errors.Select(e => e.Pointer).ToList(); }
        Assert.Empty(Errors("""{ "text": "{number}[ ({cost})]", "separator": "\n" }"""));
        Assert.Equal(["/counts/0/text"], Errors("""{ "text": "{number}[ ({cost})" }"""));
        Assert.Equal(["/counts/0/field"], Errors("""{ "text": "{number}", "field": "cost" }"""));
    }

    [Fact]
    public void The_shipped_data_files_are_named_without_their_prefix()
    {
        Assert.NotEmpty(SeedFiles.Names());
        Assert.All(SeedFiles.Names(), n => { Assert.EndsWith(".xlsx", n); Assert.DoesNotContain(SeedFiles.Prefix, n); });
    }

    [Fact]
    public void The_statuses_of_a_flow_are_rows_with_who_is_responsible_and_when()
    {
        var flow = ModelFlow.Parse("shop.order", """
            { "slug": "order", "model": "order",
              "statuses": [
                { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
                { "slug": "check", "title": { "en": "Check", "fa": "بررسی" }, "responsible": { "kind": "responsibility", "key": "Checker", "when": "record['cost'] > 10", "skip": "pass" } },
                { "slug": "done", "title": { "en": "Done", "fa": "تمام" }, "final": true } ],
              "transitions": [
                { "slug": "send", "title": { "en": "Send", "fa": "ارسال" }, "from": [ "draft" ], "to": "check", "roles": [ "Shop.Clerk" ] },
                { "slug": "pass", "title": { "en": "Pass", "fa": "تأیید" }, "from": [ "check" ], "to": "done" } ] }
            """)!;
        Assert.Equal(["draft", "check", "done"], FlowStatusesProvider.Rows(flow, false, "en").Select(r => r["slug"]));
        var row = Assert.Single(FlowStatusesProvider.Rows(flow, true, "fa"));
        Assert.Equal<(object?, object?, object?)>(("بررسی", "Checker", "record['cost'] > 10"), (row["title"], row["responsibilityKey"], row["condition"]));
        Assert.Equal(["/recordType"], new FlowStatusesProvider(null!).ValidateParameters([]).Select(e => e.Pointer));
    }

    [Fact]
    public void The_actor_parts_check_the_names_of_their_request_parameters()
    {
        Assert.Empty(new ActorFindingsProvider(null!).ValidateParameters(null));
        Assert.Equal(["/key"], new ActorFindingsProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "key": "x" }""")!).Select(e => e.Pointer));
        var resolution = new ActorResolutionProvider(null!);
        Assert.Empty(resolution.ValidateParameters((JsonObject)JsonNode.Parse("""{ "key": "key", "requester": "requesterId", "context": { "Region": "regionId" } }""")!));
        Assert.Equal(["/key", "/requester"], resolution.ValidateParameters([]).Select(e => e.Pointer));
    }

    [Theory]
    [InlineData("alphanumeric('AB-12/x 3')", "AB12x3")]
    [InlineData("alphanumeric('')", "")]
    public void Alphanumeric_keeps_letters_and_digits(string expression, string expected)
        => Assert.Equal(expected, ExpressionCompiler.Compile(expression, ["values"]).Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?>() }, DateTime.Now)));

    [Fact]
    public void A_list_of_named_texts_is_read_as_lines_and_always_has_its_own_line()
    {
        var links = AdoptedLinks.Parse(JsonNode.Parse("""{ "links": "PartProperty", "key": "PartId", "value": "Name", "text": "Value", "order": "Place", "separator": " = ", "always": { "name": "SUMMARY", "text": " " } }"""))!;
        Assert.Equal("Place", links.Order);
        Assert.Equal([("SUMMARY", " "), ("Size", "10 = 12"), ("Colour", null)], links.Lines("Size = 10 = 12\r\nColour\nsize = 9\n = nothing"));   // a name once, in any case
        Assert.Equal([("Size", "1"), ("SUMMARY", "a b")], links.Lines("Size=1\nsummary =  a   b "));
    }

    [Fact]
    public void Waiting_for_me_is_a_condition_of_its_own_and_no_field()
    {
        Assert.True(RecordWhere.IsWhere(JsonNode.Parse("""{ "candidate": true }"""), true));
        Assert.Empty(RecordWhere.FieldNames((JsonObject)JsonNode.Parse("""{ "candidate": true }""")!));
        Assert.Equal(["candidate"], RecordWhere.FieldNames((JsonObject)JsonNode.Parse("""{ "candidate": 5 }""")!));   // a field of that name still compares
    }
}
