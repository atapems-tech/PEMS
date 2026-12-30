using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the path of a tree model (lookup <c>path</c>, options <c>path</c>), and what the functional location asks of every write. No database.
/// </summary>
public sealed class AssetsLocationShippedTests
{
    private static JsonObject Model(string slug) => ShippedDefinitions.Payload("model", "assets." + slug);

    [Fact]
    public void A_location_always_has_a_code_and_a_name()
    {
        var fields = Model("functional-location")["fields"]!.AsArray();
        Assert.All(new[] { "code", "name" }, name => Assert.True((bool?)fields.Single(f => (string?)f!["slug"] == name)!["required"]));   // of every write
    }

    [Fact]
    public void The_parent_of_a_tree_model_is_found_by_its_lookup()
    {
        var type = ModelRecords.Parse("assets", "functional-location", Model("functional-location").ToJsonString());

        Assert.Equal("parent", RecordLookupPaths.ParentOf(type)!.Name);
        Assert.Equal("parent-equipment", RecordLookupPaths.ParentOf(ModelRecords.Parse("assets", "equipment", Model("equipment").ToJsonString()))!.Name);
        Assert.Null(RecordLookupPaths.ParentOf(ModelRecords.Parse("assets", "asset", Model("asset").ToJsonString())));
    }

    // ---- the path of a tree model (engine input)

    private static readonly Dictionary<int, (int? Parent, string Text)> Nodes = new()
    {
        [1] = (null, "PLANT"), [2] = (1, "AREA"), [3] = (2, "UNIT"), [4] = (9, "ORPHAN"), [5] = (6, "LOOP-A"), [6] = (5, "LOOP-B"),
    };

    [Fact]
    public void A_path_is_the_label_of_the_row_and_of_its_ancestors_root_first()
    {
        Assert.Equal("PLANT / AREA / UNIT", RecordLookupPaths.Path(Nodes, 3, " / ", 20));
        Assert.Equal("PLANT", RecordLookupPaths.Path(Nodes, 1, " / ", 20));
        Assert.Equal("PLANT > AREA", RecordLookupPaths.Path(Nodes, 2, " > ", 20));
        Assert.Equal("AREA PLANT / AREA", RecordLookupPaths.Shown(System.Text.Json.Nodes.JsonNode.Parse("""{ "own": true }"""), Nodes, 2, 20));   // SCRUM-1385: the own label first
    }

    [Fact]
    public void A_path_ends_at_a_missing_ancestor_a_cycle_or_the_depth_of_the_tree()
    {
        Assert.Equal("ORPHAN", RecordLookupPaths.Path(Nodes, 4, " / ", 20));
        Assert.Equal("LOOP-B / LOOP-A", RecordLookupPaths.Path(Nodes, 5, " / ", 20));
        Assert.Equal("AREA / UNIT", RecordLookupPaths.Path(Nodes, 3, " / ", 2));
        Assert.Null(RecordLookupPaths.Path(Nodes, 77, " / ", 20));
    }

    [Theory]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": true }""", true)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": { "separator": " > " } }""", true)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": "yes" }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "label": "{code} {name}", "path": true }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "path": true }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": true, "visibleAs": "seen" }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": { "separator": "123456789" } }""", false)]
    public void The_path_of_a_lookup_is_checked(string lookup, bool fits)
    {
        var errors = new List<DefinitionFieldError>();

        RecordLookupPaths.Check((JsonObject)JsonNode.Parse(lookup)!, 0, errors);

        Assert.Equal(fits, errors.Count == 0);
    }

    [Theory]
    [InlineData("""{ "model": "assets.functional-location", "label": "code", "path": true }""", true)]
    [InlineData("""{ "model": "assets.functional-location", "label": "{code} {name}", "path": true }""", false)]
    public void The_path_of_the_options_is_checked(string parameters, bool fits)
    {
        var errors = new List<DefinitionFieldError>();

        RecordLookupPaths.CheckOptions((JsonObject)JsonNode.Parse(parameters)!, errors);

        Assert.Equal(fits, errors.Count == 0);
    }
}
