using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// one grant for every permission the same roles get: <c>{ "roles": [...], "permissions": [ "a", "b" ] }</c> in the <c>grants</c> of a permission set of a
/// container is a grant of each of the permissions, written out before the container is read. The order of the grants of a set says nothing.
/// tools/unify/grant_shapes.py holds the same rule.
/// </summary>
public static class GrantShapes
{
    private const string One = "permission", Many = "permissions", Grants = "grants";

    /// <summary>The sections of a container with one grant for each permission; <paramref name="payload"/> itself when they are so already.</summary>
    public static JsonObject Whole(JsonObject payload)
    {
        if (!Lists(payload).Any(IsShort)) return payload;
        var whole = (JsonObject)payload.DeepClone();
        WriteOut(whole);
        return whole;
    }

    /// <summary>Writes the grants out in <paramref name="payload"/> itself, before a designer changes one of them.</summary>
    public static void WriteOut(JsonObject payload)
    {
        foreach (var grants in Lists(payload).Where(IsShort).ToList())
        {
            var each = grants.SelectMany(Each).ToList();
            grants.Clear();
            foreach (var grant in each) grants.Add(grant);
        }
    }

    private static IEnumerable<JsonArray> Lists(JsonObject payload)
        => (payload[Many] as JsonObject ?? new JsonObject()).Select(set => ((set.Value as JsonObject)?["payload"] as JsonObject)?[Grants]).OfType<JsonArray>();

    private static bool IsShort(JsonArray grants) => grants.Any(g => (g as JsonObject)?[Many] is JsonArray);

    private static IEnumerable<JsonNode?> Each(JsonNode? written)
    {
        if (written is not JsonObject grant || grant[Many] is not JsonArray permissions) return [written?.DeepClone()];
        var rest = grant.Where(p => p.Key is not (One or Many)).ToList();
        return permissions.Select(permission => (JsonNode?)new JsonObject(rest.Prepend(KeyValuePair.Create(One, permission))
            .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))));
    }
}
