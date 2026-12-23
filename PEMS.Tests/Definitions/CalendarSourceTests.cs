using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1067: the data provider calendar: the chosen period as one row, or its months. Pure: today is given.</summary>
public sealed class CalendarSourceTests
{
    private static readonly DateTime Today = new(2026, 12, 23, 15, 30, 0);

    [Theory]
    [InlineData("ThisMonth", "2026-12-01", "2027-01-01")]
    [InlineData("LastMonth", "2026-11-01", "2026-12-01")]
    [InlineData("ThisQuarter", "2026-10-01", "2027-01-01")]
    [InlineData("ThisYear", "2026-01-01", "2027-01-01")]
    [InlineData("nonsense", "2026-12-01", "2027-01-01")]
    public void A_named_period_ends_on_the_first_day_after_it(string period, string start, string end)
        => Assert.Equal<(DateTime?, DateTime?)>((DateTime.Parse(start), DateTime.Parse(end)), CalendarProvider.Resolve(period, null, null, Today));

    [Fact]
    public void A_custom_period_holds_both_days_in_either_order_and_an_open_side_stays_open()
    {
        var (a, b) = (new DateTime(2026, 3, 10), new DateTime(2026, 2, 1));
        Assert.Equal<(DateTime?, DateTime?)>((b, a.AddDays(1)), CalendarProvider.Resolve("Custom", a, b, Today));
        Assert.Equal((null, a.AddDays(1)), CalendarProvider.Resolve("Custom", null, a, Today));
        Assert.Equal((null, null), CalendarProvider.Resolve("All", a, b, Today));
    }

    [Fact]
    public void The_period_is_one_row_and_the_months_cover_it()
    {
        var one = Assert.Single(CalendarProvider.Rows("period", "LastMonth", null, null, Today));
        Assert.Equal<(object?, object?, object?, object?)>(("LastMonth", "2026-11-01", "2026-12-01", "2026-11-30"), (one["period"], one["start"], one["end"], one["last"]));
        var months = CalendarProvider.Rows("month", "Custom", new DateTime(2026, 1, 15), new DateTime(2026, 3, 1), Today);
        Assert.Equal(["2026-01", "2026-02", "2026-03"], months.Select(m => m["key"]));
        var open = CalendarProvider.Rows("month", "All", null, null, Today);
        Assert.Equal(12, open.Count);   // an open start: the last twelve months
        Assert.Equal<(object?, object?)>(("2026-01", "2026-12"), (open[0]["key"], open[^1]["key"]));
        Assert.Equal(CalendarProvider.MaxMonths, CalendarProvider.Rows("month", "Custom", new DateTime(1990, 1, 1), Today, Today).Count);
    }

    [Theory]
    [InlineData("""{ "unit": "month", "preset": "All", "openMonths": 6 }""", null)]
    [InlineData("""{ "unit": "week" }""", "/unit")]
    [InlineData("""{ "preset": "Someday" }""", "/preset")]
    [InlineData("""{ "months": 3 }""", "/months")]
    public void The_parameters_are_checked(string json, string? pointer)
    {
        var errors = new CalendarProvider().ValidateParameters((JsonObject)JsonNode.Parse(json)!);
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }
}
