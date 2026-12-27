namespace PEMS.Web.Definitions;

/// <summary>Walks through a tree given as the id of a row to the id of its parent. A loop in the rows is walked once. Pure.</summary>
public static class TreeWalk
{
    /// <summary>The node and its ancestors.</summary>
    public static IReadOnlyList<int> Up(IReadOnlyDictionary<int, int?> parents, int node)
    {
        var found = new List<int>();
        var met = new HashSet<int>();
        for (int? at = node; at is { } id && met.Add(id); at = parents.GetValueOrDefault(id)) found.Add(id);
        return found;
    }

    /// <summary>The node and everything under it.</summary>
    public static IReadOnlyList<int> Down(IReadOnlyDictionary<int, int?> parents, int node)
    {
        var children = parents.Where(p => p.Value is not null).ToLookup(p => p.Value!.Value, p => p.Key);
        var found = new List<int> { node };
        var met = new HashSet<int> { node };
        for (var i = 0; i < found.Count; i++) found.AddRange(children[found[i]].Where(met.Add));
        return found;
    }

    /// <summary>The whole tree the node stands in, its topmost row first; nothing when the node is not a row.</summary>
    public static IReadOnlyList<int> All(IReadOnlyDictionary<int, int?> parents, int node)
        => parents.ContainsKey(node) ? Down(parents, Up(parents, node).Last(parents.ContainsKey)) : [];

    /// <summary>The rows whose chain of parents never ends: a row in a loop, or under one. A parent that is not a row ends the chain.</summary>
    public static IReadOnlyList<int> Loops(IReadOnlyDictionary<int, int?> parents)
    {
        var ends = new Dictionary<int, bool>();   // whether the chain of a row ends, for every row that was walked
        foreach (var start in parents.Keys)
        {
            var walked = new HashSet<int>();
            int? at = start;
            while (at is { } id && !ends.ContainsKey(id) && parents.ContainsKey(id) && walked.Add(id)) at = parents[id];
            var end = at is not { } last || (ends.TryGetValue(last, out var known) ? known : !parents.ContainsKey(last));
            foreach (var id in walked) ends[id] = end;
        }
        return ends.Where(e => !e.Value).Select(e => e.Key).ToList();
    }
}
