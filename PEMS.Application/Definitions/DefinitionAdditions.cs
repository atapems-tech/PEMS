using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1415: what the product adds to a part the customer changed reaches the customer: a property, or an entry of a list told by its <c>slug</c> or <c>name</c>, that the version shipped
/// before had not and the customer has not. All else stays the customer's: what they changed, what they removed, and whole every object the customer changed a plain value of or the product took something out of. An <c>access</c> the customer changed anywhere stays whole: an addition would open
/// something they closed.
/// </summary>
public static class DefinitionAdditions
{
    public static void Take(JsonObject mine, JsonObject before, JsonObject now)
    {
        var open = before.All(p => now.ContainsKey(p.Key) && (p.Value is JsonObject or JsonArray || JsonNode.DeepEquals(p.Value, mine[p.Key])));
        foreach (var (name, value) in now)
            if (!before.TryGetPropertyValue(name, out var was))
            {
                if (open && !mine.ContainsKey(name)) mine[name] = value?.DeepClone();
            }
            else if (mine[name] is JsonObject own && was is JsonObject old && value is JsonObject next)
            {
                if (name != "access" || JsonNode.DeepEquals(own, old)) Take(own, old, next);
            }
            else if (mine[name] is JsonArray list && was is JsonArray oldList && value is JsonArray nextList) TakeEntries(list, oldList, nextList);
    }

    private static void TakeEntries(JsonArray mine, JsonArray before, JsonArray now)
    {
        if (Names(mine) is not { } own || Names(before) is not { } old || Names(now) is not { } next || !old.All(next.Contains)) return;
        for (var i = 0; i < next.Count; i++)
            if (!old.Contains(next[i]) && !own.Contains(next[i])) mine.Add(now[i]!.DeepClone());
    }

    /// <summary>The names of the entries; null when one has none.</summary>
    private static List<string>? Names(JsonArray list)
    {
        var names = list.Select(e => e is JsonObject o ? ModelFieldLines.Str(o["slug"]) ?? ModelFieldLines.Str(o["name"]) : null).OfType<string>().ToList();
        return names.Count == list.Count ? names : null;
    }
}
