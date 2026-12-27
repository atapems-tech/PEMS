using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The word <c>tree</c> of a where: its shape, its walks and its condition, and the older words that are read as it. No database.</summary>
public sealed class RecordTreeWhereTests
{
    // 1 > 2 > 4, 1 > 3; 5 > 6 is another tree; the parent of 7 is not a row; 8 and 9 are a loop, 10 stands under it
    private static readonly Dictionary<int, int?> Rows = new() { [1] = null, [2] = 1, [3] = 1, [4] = 2, [5] = null, [6] = 5, [7] = 70, [8] = 9, [9] = 8, [10] = 8 };

    [Fact]
    public void A_walk_gives_the_part_of_the_tree_its_side_names_and_ends_on_a_loop()
    {
        Assert.Equal([4, 2, 1], TreeWalk.Up(Rows, 4));
        Assert.Equal([8, 9], TreeWalk.Up(Rows, 8));
        Assert.Equal([1, 2, 3, 4], TreeWalk.Down(Rows, 1));
        Assert.Equal([99], TreeWalk.Down(Rows, 99));   // a node that is not a row is only itself
        Assert.Equal([1, 2, 3, 4], TreeWalk.All(Rows, 4));
        Assert.Equal([5, 6], TreeWalk.All(Rows, 6));
        Assert.Equal([7], TreeWalk.All(Rows, 7));
        Assert.Equal([8, 9, 10], TreeWalk.All(Rows, 8).Order());
        Assert.Empty(TreeWalk.All(Rows, 99));
        Assert.Equal([8, 9, 10], TreeWalk.Loops(Rows).Order());
    }

    [Theory]
    [InlineData("""{ "class": { "tree": { "of": "param:class?" } } }""", true)]
    [InlineData("""{ "class": { "tree": { "of": 5, "side": "down", "model": "shop.class", "parent": "parent", "active": true, "orEmpty": true } } }""", true)]
    [InlineData("""{ "id": { "tree": { "of": "param:id", "side": "all" } } }""", true)]
    [InlineData("""{ "id": { "tree": { "side": "loop" } } }""", true)]
    [InlineData("""{ "class": { "tree": { "of": { "recordType": "shop.product", "field": "class", "where": { "code": "param:code" }, "optional": true } } } }""", true)]
    [InlineData("""{ "class": { "tree": { "of": { "recordType": "shop.product", "field": "class" } } } }""", false)]
    [InlineData("""{ "class": { "tree": { "of": { "recordType": "shop.product", "field": "class", "where": { "class": { "tree": { "of": 5 } } } } } } }""", false)]
    [InlineData("""{ "class": { "tree": {} } }""", false)]
    [InlineData("""{ "class": { "tree": { "side": "loop", "of": 5 } } }""", false)]
    [InlineData("""{ "class": { "tree": { "of": 5, "side": "sideways" } } }""", false)]
    [InlineData("""{ "class": { "tree": { "of": 5, "depth": 2 } } }""", false)]
    [InlineData("""{ "$or": [ { "a": 1 }, { "class": { "tree": { "of": 5 } } } ] }""", false)]   // resolved at the top level of a where only
    public void The_word_has_one_shape(string where, bool fits) => Assert.Equal(fits, RecordWhere.IsWhere(JsonNode.Parse(where), requireEntry: true));

    [Theory]
    [InlineData("""{ "of": 5 }""", "1 = 0")]   // not resolved: no row
    [InlineData("""{ "ids": [], "orEmpty": false }""", "1 = 0")]
    [InlineData("""{ "ids": [], "orEmpty": true }""", "[c] IS NULL")]
    [InlineData("""{ "ids": [1, 2], "orEmpty": false }""", "[c] IN (1, 2)")]
    [InlineData("""{ "ids": [1, 2], "orEmpty": true }""", "([c] IS NULL OR [c] IN (1, 2))")]
    public void The_condition_names_the_ids(string resolved, string sql) => Assert.Equal(sql, RecordTreeWhere.Sql("[c]", JsonNode.Parse(resolved)!.AsObject()));

    [Theory]
    [InlineData("""{ "class": { "inTree": { "entity": "EquipmentClass", "parent": "ParentId", "of": "param:c?", "side": "up", "orEmpty": true } } }""",
        """{"class":{"tree":{"model":"assets.equipment-class","of":"param:c?","side":"up","orEmpty":true}}}""")]
    [InlineData("""{ "parent": { "treeOf": { "id": "param:id", "active": true } } }""", """{"id":{"tree":{"of":"param:id","side":"all","parent":"parent","active":true}}}""")]
    [InlineData("""{ "parent": { "endless": true }, "name": "x" }""", """{"id":{"tree":{"side":"loop","parent":"parent"}},"name":"x"}""")]
    public void An_older_word_is_read_as_the_word_of_today(string older, string today)
    {
        var read = OldWords.Read(new JsonObject { ["sources"] = new JsonArray(new JsonObject { ["where"] = JsonNode.Parse(older) }) })["sources"]![0]!["where"]!;
        Assert.Equal(today, read.ToJsonString());
        Assert.True(RecordWhere.IsWhere(read, requireEntry: true));
        var whole = JsonNode.Parse(today)!.AsObject();
        Assert.Same(whole, OldWords.Read(whole));
    }
}
