using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302 (A11 of SCRUM-1250), heavy: a model's tree lookup refuses a move under the record's own child on SQL Server. Run after R17.</summary>
public sealed class TreeRulesSqlTests
{
    private const string Location = """
        { "fields": [
            { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "parent", "type": "lookup", "target": "@module.location", "tree": true, "title": { "fa": "والد", "en": "Parent" } } ] }
        """;

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    [Fact]
    public async Task Moving_a_location_under_its_child_is_refused()
    {
        await using var h = await ModelSqlHarness.StartAsync(("location", Location));
        var map = new JsonObject { ["name"] = "name", ["parent"] = "parent" };
        var site = (await h.CreateAsync("location", map, Values(("name", "site"), ("parent", null)))).Returned!["id"];
        var hall = (await h.CreateAsync("location", map, Values(("name", "hall"), ("parent", site)))).Returned!["id"];
        var moved = await h.UpdateAsync("location", new JsonObject { ["parent"] = "parent" }, Values(("id", site), ("parent", hall)));
        Assert.False(moved.Ok);
        Assert.Equal("parent", Assert.Single(moved.FieldErrors!).Key);
    }

    [Fact]
    public async Task Moving_a_location_counts_the_levels_below_it()
    {
        // maxDepth 3: site > hall > room is full; moving hall (with room) under a second site's wing would make four levels
        await using var h = await ModelSqlHarness.StartAsync(("location", Location.Replace("\"tree\": true,", "\"tree\": true, \"maxDepth\": 3,", StringComparison.Ordinal)));
        var map = new JsonObject { ["name"] = "name", ["parent"] = "parent" };
        var site = (await h.CreateAsync("location", map, Values(("name", "site"), ("parent", null)))).Returned!["id"];
        var hall = (await h.CreateAsync("location", map, Values(("name", "hall"), ("parent", site)))).Returned!["id"];
        Assert.True((await h.CreateAsync("location", map, Values(("name", "room"), ("parent", hall)))).Ok);
        var other = (await h.CreateAsync("location", map, Values(("name", "other"), ("parent", null)))).Returned!["id"];
        var wing = (await h.CreateAsync("location", map, Values(("name", "wing"), ("parent", other)))).Returned!["id"];
        var deep = await h.UpdateAsync("location", new JsonObject { ["parent"] = "parent" }, Values(("id", hall), ("parent", wing)));
        Assert.False(deep.Ok);
        Assert.Equal("parent", Assert.Single(deep.FieldErrors!).Key);
        Assert.True((await h.UpdateAsync("location", new JsonObject { ["parent"] = "parent" }, Values(("id", hall), ("parent", other)))).Ok);
    }
}
