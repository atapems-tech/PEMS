using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1492: the starting rows of a module as a table (the same cases as tools/unify/test_seed_rows.py).</summary>
public sealed class SeedRowsTests
{
    private static JsonObject Seed(string list) => (JsonObject)JsonNode.Parse($$"""{ "seed": { "shop-kinds": { "payload": {{list}} } } }""")!;
    private static JsonNode Rows(string list) => SeedRows.Whole(Seed(list))["seed"]!["shop-kinds"]!["payload"]!;

    [Fact]
    public void A_row_is_the_list_of_its_values()
    {
        var expected = JsonNode.Parse("""
            { "list": "kinds", "addMissing": ["code"], "rows": [
              { "key": "PUMP", "links": { "classes": ["ROTATING", "FLUID"] }, "values": { "code": "PUMP", "order": 10 } },
              { "key": "FAN", "values": { "code": "FAN" } } ] }
            """);
        var given = Rows("""
            { "list": "kinds", "addMissing": ["code"], "columns": ["code", "order", "links.classes"],
              "rows": [ ["PUMP", 10, ["ROTATING", "FLUID"]], ["FAN", null, null] ] }
            """);
        Assert.True(JsonNode.DeepEquals(expected, given), given.ToJsonString());

        var whole = Seed(expected!.ToJsonString());
        Assert.Same(whole, SeedRows.Whole(whole));
    }

    [Theory]
    [InlineData("""{ "columns": ["key", "name"], "rows": [ ["a", "x"] ] }""", "a")]
    [InlineData("""{ "keyField": "name", "columns": ["name"], "rows": [ ["x"] ] }""", "x")]
    [InlineData("""{ "table": { "matchBy": ["b", "a"] }, "columns": ["a", "b"], "rows": [ ["1", "2"] ] }""", "2.1")]
    public void The_key_of_a_row_is_said_or_follows_from_what_tells_it_apart(string list, string key)
        => Assert.Equal(key, (string?)Rows(list)["rows"]![0]!["key"]);

    [Fact]
    public void A_row_of_another_length_is_refused()
    {
        var list = Rows("""{ "list": "kinds", "owner": "platform", "columns": ["key", "name"], "rows": [ ["a"] ] }""");
        Assert.Contains(new ReferenceDataPart().Validate(list.ToJsonString(), new DefinitionLimits()), e => e.Pointer == "/rows/0" && e.Code == "wrong-type");
    }
}
