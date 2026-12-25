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
