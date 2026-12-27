using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>
/// Reads the words of an earlier version in a definition a customer changed, as the words of today:
/// <list type="bullet">
/// <item><c>"class": { "inTree": { "entity": "Name", "parent": "ParentId", "of": ... } }</c> is <c>"class": { "tree": { "model": "module.model", "of": ... }
/// }</c>;</item>
/// <item><c>"parent": { "treeOf": { "id": ..., "active": true } }</c> is <c>"id": { "tree": { "of": ..., "side": "all", "parent": "parent", "active": true }
/// }</c>;</item>
/// <item><c>"parent": { "endless": true }</c> is <c>"id": { "tree": { "side": "loop", "parent": "parent" } }</c>.</item>
/// </list>
/// The definitions of the package use none of them. The payload is changed only where it holds one.
/// </summary>
public static class OldWords
{
    /// <summary>The payload in the words of today; the payload itself when it has no old word.</summary>
    public static JsonObject Read(JsonObject payload)
    {
        if (!Holds(payload)) return payload;
        var read = payload.DeepClone().AsObject();
        Change(read);
        return read;
    }

    private static bool Holds(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => Tree(p.Key, p.Value) is not null || Holds(p.Value)),
        JsonArray list => list.Any(Holds),
        _ => false,
    };

    private static void Change(JsonNode? node)
    {
        if (node is JsonArray list) { foreach (var item in list) Change(item); return; }
        if (node is not JsonObject o) return;
        foreach (var (name, value) in o.ToList())
        {
            Change(value);
            if (Tree(name, value) is not { } tree || tree.Name != name && o.ContainsKey(tree.Name)) continue;
            var at = o.IndexOf(name);
            o.RemoveAt(at);
            o.Insert(at, tree.Name, new JsonObject { ["tree"] = tree.Words });
        }
    }

    private static (string Name, JsonObject Words)? Tree(string name, JsonNode? value)
    {
        if (value is not JsonObject { Count: 1 } entry) return null;
        if (entry["inTree"] is JsonObject inTree && Word(inTree["entity"]) is { } entity)
            return (name, Lines.Over(new() { ["model"] = OldTargets.Model(ModelTargets.Platform + entity) },
                inTree.Where(p => p.Key is not ("entity" or "parent"))));
        if (entry["treeOf"] is JsonObject own)
            return ("id", Lines.Over(new() { ["of"] = own["id"]?.DeepClone(), ["side"] = "all", ["parent"] = name }, own.Where(p => p.Key != "id")));
        return entry["endless"] is JsonValue on && on.TryGetValue<bool>(out var endless) && endless ? ("id", new() { ["side"] = "loop", ["parent"] = name })
            : null;
    }
}
