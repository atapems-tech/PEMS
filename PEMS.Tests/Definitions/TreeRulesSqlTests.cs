using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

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

    [Fact]
    public async Task The_tree_nodes_source_answers_one_level_at_a_time()
    {
        var titled = Location.Replace("{ \"fields\"", "{ \"titleField\": \"name\", \"fields\"", StringComparison.Ordinal);
        await using var h = await ModelSqlHarness.StartAsync(("location", titled));
        var map = new JsonObject { ["name"] = "name", ["parent"] = "parent" };
        var site = (await h.CreateAsync("location", map, Values(("name", "site"), ("parent", null)))).Returned!["id"];
        var hall = (await h.CreateAsync("location", map, Values(("name", "hall"), ("parent", site)))).Returned!["id"];
        Assert.True((await h.CreateAsync("location", map, Values(("name", "yard"), ("parent", site)))).Ok);
        Assert.True((await h.CreateAsync("location", map, Values(("name", "room"), ("parent", hall)))).Ok);
        var info = ModelInfo.From(new PublishedDefinition(SlugKinds.Model, h.Key("location"), "core", 1, h.Own(titled), "h-location", """{ "fa": "مکان", "en": "Location" }"""))!;
        var parameters = ModelDefaults.TreeNodes(info, ModelDefaults.TreeParent(info)!)["parameters"]!.AsObject()
            .ToDictionary(p => p.Key, p => (string?)(p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? text : p.Value!.ToJsonString()), StringComparer.Ordinal);
        async Task<List<Dictionary<string, object?>>> Level(string? parentId, string? q = null)
        {
            var query = new List<KeyValuePair<string, string?>>();
            if (q is not null) query.Add(new("q", q));
            var asked = parentId is null ? null : new Dictionary<string, string?> { ["parentId"] = parentId };
            var (items, _) = await new RecordGridProvider(h.Scopes).QueryAsync(new GridDataRequest(GridRequest.FromQuery(query), "en", ["Tester"], "tester", parameters, asked), CancellationToken.None);
            return items.Cast<Dictionary<string, object?>>().ToList();
        }
        var roots = await Level(null);
        Assert.Equal(("site", true), ((string?)Assert.Single(roots)["text"], (bool)roots[0]["hasChildren"]!));
        var under = await Level(site);
        Assert.Equal(["hall", "yard"], under.Select(n => (string?)n["text"]).ToArray());
        Assert.Equal([true, false], under.Select(n => (bool)n["hasChildren"]!).ToArray());
        Assert.Equal(hall, (string?)under[0]["value"]);
        // a search is a flat list over the whole tree
        Assert.Equal("room", (string?)Assert.Single(await Level(null, "roo"))["text"]);
        // SCRUM-1379: a where that takes rows of a model still tells which rows have children
        var where = parameters.GetValueOrDefault("where") is { } own ? JsonNode.Parse(own)!.AsObject() : [];
        where["name"] = new JsonObject { ["inRows"] = new JsonObject { ["model"] = h.Key("location"), ["take"] = "name" } };
        parameters["where"] = where.ToJsonString();
        var narrowed = await Level(site);
        Assert.Equal([true, false], narrowed.Select(n => (bool)n["hasChildren"]!).ToArray());
    }
}
