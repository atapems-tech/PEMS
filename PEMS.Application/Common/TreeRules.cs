namespace PEMS.Application.Common;

/// <summary>Why a new parent does not fit a tree.</summary>
public enum TreeProblem
{
    /// <summary>The node would sit under itself (or the parent chain already loops).</summary>
    Cycle = 1,
    /// <summary>The tree would be deeper than allowed.</summary>
    TooDeep = 2,
}

/// <summary>
/// SCRUM-1302 (E1-A7, A11): the shared tree check of a parent field, taken out of the tag tree (<see cref="TagTreeRules"/>) for the record engine's <c>tree</c> lookups too.
/// It walks the parent chain up from the new parent: reaching the node itself, or a node seen before, is a cycle; a chain whose depth plus the moved part's height passes the limit is too deep.
/// </summary>
public static class TreeRules
{
    /// <summary>The problem of putting <paramref name="id"/> (null while new) under <paramref name="newParent"/>; null when it fits. <paramref name="parentOf"/> gives a node's parent (null for a root
    /// or a node that is gone). <paramref name="below"/> is the height of the moved part (the node itself = 1).</summary>
    public static async ValueTask<TreeProblem?> WouldCycleAsync(int? id, int? newParent, Func<int, ValueTask<int?>> parentOf, int maxDepth, int below = 1)
    {
        if (newParent is not int start) return null;
        var seen = new HashSet<int>();
        for (int? current = start; current is int node; current = await parentOf(node))
            if (node == id || !seen.Add(node)) return TreeProblem.Cycle;
        return (long)seen.Count + below > maxDepth ? TreeProblem.TooDeep : null;
    }

    /// <summary>
    /// SCRUM-1302 (A11): the height of the subtree under <paramref name="id"/> (the node alone = 1), read one level at a time: <paramref name="childrenOf"/> gives the children of every node of a
    /// level. A node seen before (a loop in old data) is not counted again; the walk stops once the height passes <paramref name="limit"/> (it answers limit + 1 then).
    /// </summary>
    public static async ValueTask<int> HeightAsync(int id, Func<IReadOnlyList<int>, ValueTask<IReadOnlyList<int>>> childrenOf, int limit)
    {
        var seen = new HashSet<int> { id };
        IReadOnlyList<int> level = [id];
        var height = 1;
        while (height <= limit)
        {
            var next = (await childrenOf(level)).Where(seen.Add).ToList();
            if (next.Count == 0) return height;
            height++;
            level = next;
        }
        return height;
    }

    /// <summary>The same height over children already in memory.</summary>
    public static int Height(int id, Func<int, IEnumerable<int>> childrenOf, int limit)
        => HeightAsync(id, level => ValueTask.FromResult<IReadOnlyList<int>>(level.SelectMany(childrenOf).ToList()), limit).GetAwaiter().GetResult();

    /// <summary>The same check over parents already in memory.</summary>
    public static TreeProblem? WouldCycle(int? id, int? newParent, Func<int, int?> parentOf, int maxDepth, int below = 1)
        => WouldCycleAsync(id, newParent, node => ValueTask.FromResult(parentOf(node)), maxDepth, below).GetAwaiter().GetResult();
}
