using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1398: the words every where shares: an operator as grid filters, and the values a request gives (<c>param:name</c>, optional with <c>?</c>).</summary>
public sealed class WhereWordsTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void An_operator_becomes_grid_filters_and_now_is_the_time_of_the_read()
    {
        Assert.Equal([new GridFilter("status", "in", "Open,Held")], WhereWords.Filters("status", "in", JsonNode.Parse("""["Open", "Held"]""")));
        Assert.Equal([new GridFilter("status", "ne", "Open"), new GridFilter("status", "ne", "Held")], WhereWords.Filters("status", "notIn", JsonNode.Parse("""["Open", "Held"]""")));
        var before = Assert.Single(WhereWords.Filters("due", "lt", JsonValue.Create("$now")));
        Assert.True((DateTime.Now - DateTime.Parse(before.Value, CultureInfo.InvariantCulture)).Duration() < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Now_is_the_utc_time_on_a_column_kept_in_utc_and_the_clock_can_be_set()
    {
        using var at = PEMS.Application.Common.Clock.At(new Fixed(new DateTimeOffset(2026, 3, 2, 21, 0, 0, TimeSpan.Zero)));
        Assert.Equal("2026-03-02T21:00:00.0000000", Assert.Single(WhereWords.Filters("created-at", "lt", JsonValue.Create("$now"), utc: true)).Value);
        Assert.StartsWith("2026-03-03T00:30:00.0000000", Assert.Single(WhereWords.Filters("due", "lt", JsonValue.Create("$now"))).Value);
    }

    private sealed class Fixed(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromMinutes(210), "test", "test");
    }

    [Fact]
    public void A_parameter_has_a_name_and_may_be_optional()
    {
        Assert.Equal(("project", false), WhereWords.ParamOf(JsonValue.Create("param:project")));
        Assert.Equal(("project", true), WhereWords.ParamOf(JsonValue.Create("param:project?")));
        Assert.All(["project", "param:", "param:?"], text => Assert.Null(WhereWords.ParamOf(JsonValue.Create(text))));
        Assert.True(WhereWords.HasParam(Obj("""{ "$or": [ { "a": 1 }, { "b": { "in": [ "param:x" ] } } ] }""")));
        Assert.False(WhereWords.HasParam(Obj("""{ "a": "x" }""")));
    }

    [Fact]
    public void A_missing_parameter_keeps_no_row_and_a_missing_optional_one_drops_only_its_own_condition()
    {
        var where = Obj("""{ "is-active": true, "status": "param:status?", "due": { "lt": "param:until?", "null": false } }""");
        Assert.Equal("""{"is-active":true,"due":{"null":false}}""", WhereWords.BindParams(where, _ => " ")!.ToJsonString());
        var bound = WhereWords.BindParams(where, name => name == "status" ? "Open" : "2026-12-01")!;
        Assert.Equal(("Open", "2026-12-01"), ((string?)bound["status"]!["eq"], (string?)bound["due"]!["lt"]));

        Assert.Null(WhereWords.BindParams(Obj("""{ "is-active": true, "document": "param:id" }"""), _ => null));
        var plain = Obj("""{ "is-active": true }""");
        Assert.Same(plain, WhereWords.BindParams(plain, _ => null));   // nothing to bind
    }
}
