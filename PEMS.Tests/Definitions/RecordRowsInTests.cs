using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1087: three generic inputs the report pages are built on: rows whose field holds a value of another model's rows, the named period of a report, and numbers of a tile.</summary>
public sealed class RecordRowsInTests
{
    private static JsonNode Json(string text) => JsonNode.Parse(text)!;

    // ------------------------------------------------------------------ inRows

    [Theory]
    [InlineData("""{ "contract": { "inRows": { "model": "shop.order" } } }""")]
    [InlineData("""{ "contract": { "inRows": { "model": "shop.order", "take": "contract", "where": { "customer.region": "param:region?", "is-active": true } } } }""")]
    [InlineData("""{ "contract": { "inRows": { "model": "shop.order", "where": { "customer": { "inRows": { "model": "shop.customer", "where": { "region": 3 } } } } } } }""")]
    [InlineData("""{ "$or": [ { "contract": null }, { "contract": { "inRows": { "model": "shop.order" } } } ] }""")]
    public void A_where_may_keep_the_rows_whose_field_holds_a_value_of_other_rows(string where)
        => Assert.True(RecordWhere.IsWhere(Json(where), requireEntry: true));

    [Theory]
    [InlineData("""{ "contract": { "inRows": { "take": "contract" } } }""")]                                  // no model
    [InlineData("""{ "contract": { "inRows": { "model": "Orders" } } }""")]                                   // not a model key
    [InlineData("""{ "contract": { "inRows": { "model": "shop.order", "take": "1; drop" } } }""")]            // not a field name
    [InlineData("""{ "contract": { "inRows": { "model": "shop.order", "limit": 3 } } }""")]                   // not an input of the catalog
    [InlineData("""{ "contract": { "inRows": { "model": "shop.order" }, "ne": 3 } }""")]                      // stands alone
    public void A_wrong_shape_is_refused_when_the_definition_is_checked(string where)
        => Assert.False(RecordWhere.IsWhere(Json(where), requireEntry: true));

    [Fact]
    public void Rows_in_rows_are_at_most_four_deep()
    {
        static string Deep(int levels) => levels == 0 ? """{ "a": 1 }""" : $$"""{ "a": { "inRows": { "model": "shop.order", "where": {{Deep(levels - 1)}} } } }""";

        Assert.True(RecordWhere.IsWhere(Json(Deep(RecordRowsIn.MaxDepth)), requireEntry: true));
        Assert.False(RecordWhere.IsWhere(Json(Deep(RecordRowsIn.MaxDepth + 1)), requireEntry: true));
    }

    // ------------------------------------------------------------------ period

    private static readonly DateTime Now = new(2026, 12, 24, 15, 30, 0);

    [Theory]
    [InlineData(null, null, null, "2026-12-24", "2026-12-25")]                          // today when nothing is asked
    [InlineData("Day", "2026-12-03", null, "2026-12-03", "2026-12-04")]
    [InlineData("Month", "2026-11-17", null, "2026-11-01", "2026-12-01")]
    [InlineData("CustomRange", "2026-11-17", "2026-11-20", "2026-11-17", "2026-11-21")] // the last day counts in full
    public void A_period_is_worked_out_from_its_type_and_days(string? type, string? from, string? to, string start, string end)
    {
        var period = RecordPeriodWhere.Period(type, from, to, Now);

        Assert.NotNull(period);
        Assert.Equal(DateTime.Parse(start, System.Globalization.CultureInfo.InvariantCulture), period!.Value.Start);
        Assert.Equal(DateTime.Parse(end, System.Globalization.CultureInfo.InvariantCulture), period.Value.End);
    }

    [Theory]
    [InlineData("Year", null, null)]
    [InlineData("Week", "2026-12-03", null)]
    [InlineData("Day", "not a day", null)]
    [InlineData("CustomRange", "2026-12-03", null)]
    [InlineData("CustomRange", "2026-12-03", "2026-12-01")]
    public void A_period_that_cannot_be_worked_out_is_none(string? type, string? from, string? to) => Assert.Null(RecordPeriodWhere.Period(type, from, to, Now));

    [Fact]
    public void A_period_becomes_two_bounds_at_the_top_level_and_in_a_group_and_reads_the_request()
    {
        var where = Json("""{ "day": { "period": { "type": "param:kind?", "from": "param:from?" } }, "$or": [ { "due": { "period": { "type": "Month", "from": "2026-02-10" } } }, { "due": null } ] }""").AsObject();

        var resolved = RecordPeriodWhere.Resolve(where, name => name == "kind" ? "Month" : name == "from" ? "2026-10-05" : null, Now);

        Assert.Equal("""{"gte":"2026-10-01","lt":"2026-11-01"}""", resolved["day"]!.ToJsonString());
        Assert.Equal("""{"gte":"2026-02-01","lt":"2026-03-01"}""", resolved["$or"]![0]!["due"]!.ToJsonString());
    }

    [Fact]
    public void A_period_that_cannot_be_worked_out_keeps_no_row_and_never_all_rows()
    {
        var resolved = RecordPeriodWhere.Resolve(Json("""{ "day": { "period": { "type": "CustomRange" } } }""").AsObject(), _ => null, Now);

        Assert.True(string.CompareOrdinal(resolved["day"]!["gte"]!.GetValue<string>(), resolved["day"]!["lt"]!.GetValue<string>()) > 0);
    }

    // ------------------------------------------------------------------ numbers of a record binding

    [Theory]
    [InlineData("12340", 0, "12,340")]
    [InlineData("12340.25", 1, "12,340.3")]
    [InlineData("-7", 1, "-7.0")]
    [InlineData("", 1, "")]
    [InlineData("n/a", 1, "n/a")]
    [InlineData(null, 1, null)]
    public void A_number_is_written_with_grouped_thousands_and_its_decimals(string? value, int decimals, string? expected) => Assert.Equal(expected, RecordNumberText.Text(value, decimals));

    [Fact]
    public void Only_the_named_inputs_of_the_map_are_written_as_numbers()
    {
        var row = RecordNumberText.Apply(new JsonObject { ["cost"] = "1200.5", ["count"] = "1200" }, Json("""{ "map": { "value": "cost", "hint": "count" }, "numbers": { "value": 1 } }""").AsObject());

        Assert.Equal("1,200.5", row["cost"]!.GetValue<string>());
        Assert.Equal("1200", row["count"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{ "value": 1 }""", 0)]
    [InlineData("""{ "other": 1 }""", 1)]
    [InlineData("""{ "value": 9 }""", 1)]
    [InlineData("""{ "value": "1" }""", 1)]
    [InlineData("""{}""", 1)]
    public void The_numbers_input_is_checked(string numbers, int expected)
    {
        var errors = new List<DefinitionFieldError>();

        RecordNumberText.Check(Json(numbers), Json("""{ "value": "cost" }"""), "/record", errors);

        Assert.Equal(expected, errors.Count);
    }
}
