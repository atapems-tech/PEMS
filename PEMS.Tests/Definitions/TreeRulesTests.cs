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
