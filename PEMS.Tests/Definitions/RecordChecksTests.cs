using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1123: record-checks, the named list of checks of one record: which facts are read, under which permission, what each check answers and what the one row of a summary says. No database.</summary>
public sealed class RecordChecksTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0);

    private static JsonObject Json(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);

    private static Dictionary<string, object?> Roots(Dictionary<string, object?> record, Dictionary<string, object?> facts)
        => Row(("record", record), ("facts", facts), ("user", Row()), ("case", Row()));

    private static readonly JsonArray Checks = (JsonArray)JsonNode.Parse("""
        [ { "name": { "en": "Open" }, "pass": "record.state == 'open'", "passed": { "en": "It is open." }, "failed": { "en": "It is {= record.state}." } },
          { "name": { "en": "Lines" }, "when": "facts.rule != null", "pass": "facts.late == 0",
            "failed": [ { "when": "facts.late == 1", "text": { "en": "One line is late." } }, { "text": { "en": "{= facts.late} lines are late." } } ] },
          { "name": { "en": "Hint" }, "advisory": true, "pass": "false", "failed": { "en": "Look again." } } ]
        """)!;

    private static List<RecordChecksProvider.Answer> Ask(string state, object? rule, int late)
        => RecordChecksProvider.Ask(Checks, null, Roots(Row(("state", state)), Row(("rule", rule), ("late", late))), CultureInfo.GetCultureInfo("en"), Now).ToList();

    [Fact]
    public void A_check_whose_condition_does_not_hold_is_not_asked()
        => Assert.Equal(new[] { "Open", "Hint" }, Ask("open", null, 3).Select(a => a.Name).ToArray());

    [Theory]
    [InlineData(1, "One line is late.")]
    [InlineData(4, "4 lines are late.")]
    public void The_first_reason_that_holds_is_the_text(int late, string text)
        => Assert.Equal((false, text), (Ask("open", Row(), late)[1].Passed, Ask("open", Row(), late)[1].Detail));

    [Fact]
    public void A_check_that_cannot_be_worked_out_fails()
    {
        var checks = (JsonArray)JsonNode.Parse("""[ { "name": { "en": "Broken" }, "pass": "left(record.state)", "failed": { "en": "No." } } ]""")!;
        var answer = Assert.Single(RecordChecksProvider.Ask(checks, null, Roots(Row(("state", "open")), Row()), CultureInfo.GetCultureInfo("en"), Now));
        Assert.False(answer.Passed);
    }

    [Fact]
    public void A_summary_counts_the_failed_checks_without_the_advisory_ones_and_joins_their_texts()
    {
        var row = RecordChecksProvider.Summary(7, Ask("held", Row(), 2), Json("""{ "check": "{name}: {detail}", "join": " | " }"""));
        Assert.Equal(new object?[] { 7, false, 2, "Open: It is held. | Lines: 2 lines are late." }, new[] { row["id"], row["passed"], row["failed"], row["text"] });

        var fine = RecordChecksProvider.Summary(7, Ask("open", null, 0), Json("{}"));
        Assert.Equal(new object?[] { true, 0, "" }, new[] { fine["passed"], fine["failed"], fine["text"] });
    }

    [Fact]
    public void Only_the_facts_something_asks_for_are_read_with_the_facts_they_name()
    {
        JsonObject[] facts =
        [
            Json("""{ "as": "rule", "recordType": "shop.rule" }"""),
            Json("""{ "as": "held", "recordType": "shop.held", "where": { "kind": "param:facts.rule.kind" } }"""),
            Json("""{ "as": "waiting", "source": "order-tasks" }"""),
            Json("""{ "as": "heldBack", "recordType": "shop.held" }""")
        ];
        var needed = RecordChecksProvider.Needed(facts, JsonNode.Parse("""[ { "pass": "facts.held > 0" } ]"""), null);
        Assert.Equal(new[] { "held", "rule" }, needed.OrderBy(n => n).ToArray());
        Assert.Contains("waiting", RecordChecksProvider.Needed(facts, JsonValue.Create("facts.waiting != null")));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("close", null, "Order.Close")]
    [InlineData("close", "Order.View", "Order.View")]
    [InlineData("other", null, null)]
    public void The_record_is_read_under_the_permission_of_the_source_else_of_the_named_case(string? named, string? own, string? expected)
    {
        var shape = Json("""{ "cases": [ { "key": "close", "permission": "Order.Close" } ] }""");
        if (own is not null) shape["permission"] = own;
        Assert.Equal(expected, RecordChecksProvider.ReadUnder(shape, named));
    }

    [Theory]
    [InlineData("""{ "recordType": "shop.order" }""", "/checks")]
    [InlineData("""{ "recordType": "shop.order", "checks": [ { "name": { "en": "A", "fa": "ا" }, "pass": "other.x == 1", "failed": { "en": "No", "fa": "نه" } } ] }""", "/checks/0/pass")]
    [InlineData("""{ "list": "order-checks", "summary": { "colour": "red" } }""", "/summary/colour")]
    [InlineData("""{ "list": "order-checks", "colour": "red" }""", "/colour")]
    public void An_unknown_input_or_a_wrong_expression_is_refused(string parameters, string pointer)
        => Assert.Contains(new RecordChecksProvider(null!).ValidateParameters(Json(parameters)), e => e.Pointer == pointer);
}
