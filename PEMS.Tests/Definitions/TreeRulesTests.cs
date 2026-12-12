using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A7 of SCRUM-1250, A11): the shared tree check (TreeRules), used by the tag tree and by a model's tree lookup (RecordTrees in the rules step). Synthetic data only.
/// </summary>
public sealed class TreeRulesTests
{
    // 1 > 2 > 3 > 4 (each under the one before)
    private static readonly Dictionary<int, int?> Parents = new() { [1] = null, [2] = 1, [3] = 2, [4] = 3 };

    private const string Location = """
        { "fields": [
            { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "parent", "type": "lookup", "target": "assets.location", "tree": true, "maxDepth": 4, "title": { "fa": "والد", "en": "Parent" } } ] }
        """;

    private static PublishedDefinition Model(string key, string payload) => new(SlugKinds.Model, key, "core", 1, payload, "h-" + key, """{ "fa": "مکان", "en": "Location" }""");

    private static string Titled => Location.Replace("{ \"fields\"", "{ \"titleField\": \"name\", \"fields\"", StringComparison.Ordinal);

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    [Fact]
    public void Making_a_node_its_own_ancestor_is_a_cycle()
    {
        Assert.Equal(TreeProblem.Cycle, TreeRules.WouldCycle(2, 4, id => Parents.GetValueOrDefault(id), 10));
        Assert.Equal(TreeProblem.Cycle, TreeRules.WouldCycle(2, 2, id => Parents.GetValueOrDefault(id), 10));
        Assert.Null(TreeRules.WouldCycle(4, 1, id => Parents.GetValueOrDefault(id), 10));
        Assert.Null(TreeRules.WouldCycle(2, null, id => Parents.GetValueOrDefault(id), 10));
    }

    [Fact]
    public void A_depth_beyond_max_is_refused()
    {
        Assert.Null(TreeRules.WouldCycle(null, 3, id => Parents.GetValueOrDefault(id), 4));
        Assert.Equal(TreeProblem.TooDeep, TreeRules.WouldCycle(null, 4, id => Parents.GetValueOrDefault(id), 4));
        var parent = ModelRecords.Parse("assets", "location", Location).Field("parent")!;
        Assert.Equal(4, parent.TreeDepth);
        var refusal = RecordTrees.Rule(parent, TreeProblem.TooDeep);
        Assert.Equal("parent", refusal.Field);
        Assert.Contains("4", RecordRules.MessageOf(refusal).Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_moved_subtree_counts_its_height()
    {
        // 1 > 2 > 3 > 4, and 5 alone: moving 2 (with 3 and 4 below it, height 3) under 5 makes 5 > 2 > 3 > 4, four levels
        var children = new Dictionary<int, int[]> { [1] = [2], [2] = [3], [3] = [4] };
        IEnumerable<int> ChildrenOf(int id) => children.GetValueOrDefault(id) ?? [];
        Assert.Equal(3, TreeRules.Height(2, ChildrenOf, 10));
        Assert.Equal(1, TreeRules.Height(4, ChildrenOf, 10));
        Assert.Equal(4, TreeRules.Height(1, ChildrenOf, 10));
        var below = TreeRules.Height(2, ChildrenOf, 4);
        Assert.Null(TreeRules.WouldCycle(2, 5, id => id == 5 ? null : Parents.GetValueOrDefault(id), 4, below));
        Assert.Equal(TreeProblem.TooDeep, TreeRules.WouldCycle(2, 5, id => id == 5 ? null : Parents.GetValueOrDefault(id), 3, below));
        // the walk stops past the limit and does not count a loop in old data twice
        Assert.Equal(3, TreeRules.Height(1, ChildrenOf, 2));
        var loop = new Dictionary<int, int[]> { [1] = [2], [2] = [1] };
        Assert.Equal(2, TreeRules.Height(1, id => loop.GetValueOrDefault(id) ?? [], 10));
    }

    [Fact]
    public void The_tree_lookup_shows_as_a_tree_picker_in_the_derived_form()
    {
        var info = ModelInfo.From(Model("assets.location", Titled))!;
        Assert.Equal("parent", ModelDefaults.TreeParent(info)!.Slug);
        var form = ModelDefaults.Form(info);
        var fields = form["fields"]!.AsArray().Select(f => f!.AsObject()).ToList();
        var parent = fields.Single(f => (string?)f["name"] == "parent");
        Assert.Equal("/d/assets.location.tree-nodes", (string?)parent["tree"]!["source"]);
        Assert.Equal("assets.location.options", (string?)parent["optionsFrom"]);   // the options still label the chosen value
        Assert.Null(fields.Single(f => (string?)f["name"] == "name")["tree"]);
        var at = "/fields/" + fields.IndexOf(parent);
        Assert.DoesNotContain(new FormDefinitionKind().Validate(form.ToJsonString(), new DefinitionLimits()), e => e.Pointer.StartsWith(at, StringComparison.Ordinal));
        // a lookup to the model that is not marked tree stays a plain select
        var plain = ModelInfo.From(Model("assets.location", Titled.Replace("\"tree\": true, \"maxDepth\": 4, ", "", StringComparison.Ordinal)))!;
        Assert.Null(ModelDefaults.TreeParent(plain));
        Assert.Null(ModelDefaults.Form(plain)["fields"]!.AsArray().Single(f => (string?)f!["name"] == "parent")!["tree"]);
    }

    [Fact]
    public async Task The_tree_nodes_source_is_derived_for_a_model_with_a_tree()
    {
        var store = new DerivedModelStore(new Store(Model("assets.location", Titled), Model("assets.site", Titled.Replace("\"tree\": true, \"maxDepth\": 4, ", "", StringComparison.Ordinal))));
        var published = (await store.GetPublishedAsync("data-source", "assets.location.tree-nodes"))!;
        var source = JsonNode.Parse(published.PayloadJson)!;
        Assert.Equal("grid", (string?)source["kind"]);
        Assert.Equal("record", (string?)source["provider"]);
        Assert.Equal("assets.location.read", (string?)source["permission"]);
        Assert.Equal("assets.location", (string?)source["parameters"]!["recordType"]);
        Assert.Equal(("parent", "name"), ((string?)source["parameters"]!["nodes"]!["parent"], (string?)source["parameters"]!["nodes"]!["label"]));
        Assert.Equal(["name", "parent"], source["parameters"]!["fields"]!.AsArray().Select(n => (string?)n).ToArray());
        Assert.Equal(["name"], source["parameters"]!["search"]!.AsArray().Select(n => (string?)n).ToArray());
        Assert.True((bool)source["parameters"]!["where"]!["is-active"]!);
        Assert.Contains(("data-source", "assets.location.tree-nodes"), DerivedModelStore.DerivedKeys("assets.location"));
        // the definition check of a data source accepts the new nodes shape
        Assert.Empty(new DataSourceDefinitionKind([], [new RecordGridProvider(null!)]).Validate(published.PayloadJson, new DefinitionLimits()));
        Assert.Null(await store.GetPublishedAsync("data-source", "assets.site.tree-nodes"));   // no tree lookup, no source
    }

    [Fact]
    public void The_nodes_parameter_names_two_of_the_fields_and_not_the_whole_tree()
    {
        var grid = new RecordGridProvider(null!);
        JsonObject Parameters(string nodes, string? tree = null)
        {
            var p = new JsonObject { ["recordType"] = "assets.location", ["fields"] = new JsonArray("name", "parent"), ["nodes"] = JsonNode.Parse(nodes) };
            if (tree is not null) p["tree"] = JsonNode.Parse(tree);
            return p;
        }
        Assert.Empty(grid.ValidateParameters(Parameters("""{ "parent": "parent", "label": "name" }""")));
        Assert.Contains(grid.ValidateParameters(Parameters("""{ "parent": "owner" }""")), e => e.Pointer == "/nodes/parent");
        Assert.Contains(grid.ValidateParameters(Parameters("""{ "parent": "parent", "label": "code" }""")), e => e.Pointer == "/nodes/label");
        Assert.Empty(grid.ValidateParameters(Parameters("""{ "parent": "parent", "label": "id" }""")));   // a model without a title field is labelled by its id
        Assert.Contains(grid.ValidateParameters(Parameters("""{ "parent": "parent" }""", """{ "parent": "parent" }""")), e => e.Pointer == "/nodes" && e.Code == "overlap");
    }

    [Fact]
    public void Tag_rules_answer_as_before()
    {
        var nodes = new Dictionary<int, TagTreeRules.Node>
        {
            [1] = new(1, null, null, true), [2] = new(2, 1, null, true), [3] = new(3, 2, null, true), [4] = new(4, 3, null, true), [5] = new(5, null, 7, true),
        };
        Assert.Equal(TagTreeRules.ErrSelfParent, TagTreeRules.ValidateParent(2, 2, null, nodes));
        Assert.Equal(TagTreeRules.ErrCycle, TagTreeRules.ValidateParent(2, 3, null, nodes));
        Assert.Equal(TagTreeRules.ErrTooDeep, TagTreeRules.ValidateParent(null, 4, null, nodes));
        Assert.Equal(TagTreeRules.ErrScopeMismatch, TagTreeRules.ValidateParent(null, 5, null, nodes));
        Assert.Null(TagTreeRules.ValidateParent(4, 1, null, nodes));
        Assert.Null(TagTreeRules.ValidateParent(null, 3, null, nodes));
    }

    [Fact]
    public void Tree_on_a_lookup_to_another_model_is_refused()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(Location, new DefinitionLimits()));
        Assert.Empty(RecordTrees.Problems(ModelRecords.Parse("assets", "location", Location)));
        var other = ModelRecords.Parse("assets", "location", Location.Replace("\"target\": \"assets.location\"", "\"target\": \"assets.site\"", StringComparison.Ordinal));
        Assert.Contains("not to the model itself", Assert.Single(RecordTrees.Problems(other)), StringComparison.Ordinal);
        var onText = Location.Replace("\"maxLength\": 100,", "\"maxLength\": 100, \"tree\": true,", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(onText, new DefinitionLimits()), e => e.Pointer == "/fields/0/tree");
        var tooDeep = Location.Replace("\"maxDepth\": 4", "\"maxDepth\": 99", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(tooDeep, new DefinitionLimits()), e => e.Pointer == "/fields/1/maxDepth");
    }
}
