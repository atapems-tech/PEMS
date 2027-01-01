using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>A definition of the package: its file (<c>{kind}/{appKey}/{key}.json</c>) and what the file says.</summary>
public sealed record SeedDefinition(string File, JsonObject Envelope);

/// <summary>One change of a migration file. <paramref name="At"/> is the place in the file of the definition, a JSON pointer in which an item of a list stands
/// by its name (<c>/payload/fields/priority</c>, as in <see cref="ProductLine"/>); empty: the whole definition.</summary>
/// <param name="Adds">True for what is not there yet, false for what is.</param>
/// <param name="Value">What stands there afterwards; null: it is taken away.</param>
/// <param name="After">The item of the list a new one follows; empty: the first; null: the last.</param>
public sealed record MigrationLine(string Kind, string Key, string At, bool Adds, JsonNode? Value, string? After)
{
    /// <summary>Changes the definition; false when the place does not fit.</summary>
    internal bool Apply(IDictionary<(string AppKey, string Kind, string Key), SeedDefinition> definitions)
    {
        var id = ("core", Kind, Key);
        if (At.Length > 0) return definitions.TryGetValue(id, out var held) && ProductLines.Write(held.Envelope, At, Value, Adds, After);
        if (Value is not JsonObject given) return definitions.Remove(id);
        var whole = new JsonObject { ["kind"] = Kind, ["key"] = Key, ["appKey"] = "core" };
        foreach (var (name, value) in given) whole[name] = value?.DeepClone();
        return definitions.TryAdd(id, new($"{Kind}/core/{Key}.json", whole));
    }
}

/// <summary>A change of the product's definitions as a file without code, <c>yyyyMMddHHmmss_name.json</c> in the folder <c>Migrations</c> beside the seeds:
/// <c>{ "title": { "en", "fa" }, "back": "versions", "changes": [ { "kind": "model", "key": "desk.task", "at": "/payload/fields/due", "add": { } } ] }</c>. A
/// change says one of <c>add</c> (with <c>after</c> in a list), <c>change</c> and <c>remove: true</c>. <c>back</c> is the way back: <c>versions</c> (the
/// version before stays in the history) or <c>backup only</c>; <c>dataLossApproved</c> names the task that allows a change which loses stored data. The package of a version is its seeds with these files, one after the other, so a new and an
/// updated database get the same. Pure.</summary>
public sealed partial record DefinitionMigration(string Name, string Checksum, IReadOnlyList<MigrationLine> Lines)
{
    private static readonly string[] Ways = ["versions", "backup only"];
    private static readonly string[] Verbs = ["add", "change", "remove"];

    [GeneratedRegex(@"^20\d{12}_[A-Za-z][A-Za-z0-9_-]{0,200}$")]
    private static partial Regex NameShape();

    /// <summary>Reads a file; one that is not written right throws with its name and the reason.</summary>
    public static DefinitionMigration Read(string name, string text)
    {
        if (!NameShape().IsMatch(name)) throw Wrong(name, "the name must be yyyyMMddHHmmss_name.");
        JsonObject? root;
        try { root = JsonNode.Parse(text) as JsonObject; }
        catch (JsonException ex) { throw Wrong(name, ex.Message); }
        if (Word(root?["title"]?["en"]) is null || Word(root?["title"]?["fa"]) is null) throw Wrong(name, "title says in en and fa what changes.");
        if (!Ways.Contains(Str(root!["back"]))) throw Wrong(name, $"back is the way back: {string.Join(" or ", Ways)}.");
        if (root["changes"] is not JsonArray { Count: > 0 } changes) throw Wrong(name, "changes is a list with at least one change.");
        if (root.Select(p => p.Key).Except(["title", "back", "changes", "dataLossApproved"]).FirstOrDefault() is { } spare) throw Wrong(name, $"{spare} is not known.");
        return new(name, ChecksumOf(text), changes.Select((c, i) => LineOf(c) ?? throw Wrong(name, $"change {i + 1}: kind, key and one of {string.Join(", ", Verbs)}; "
            + "a whole definition (no at) is added with its title and payload, or removed.")).ToList());
    }

    private static MigrationLine? LineOf(JsonNode? node)
    {
        if (node is not JsonObject change || Word(change["kind"]) is not { } kind || Word(change["key"]) is not { } key) return null;
        if (change.Select(p => p.Key).Except(["kind", "key", "at", "after", .. Verbs]).Any()) return null;
        if (Verbs.Where(change.ContainsKey).ToList() is not [var verb] || change[verb] is not { } value) return null;
        var at = Str(change["at"]) ?? "";
        var fits = verb == "remove" ? On(value) : at.Length > 0 || verb == "add" && value["title"] is JsonObject && value["payload"] is JsonObject;
        return fits ? new(kind, key, at, verb == "add", verb == "remove" ? null : value, Str(change["after"])) : null;
    }

    /// <summary>Changes the definitions as the file says; <paramref name="only"/>: those of one kind. A change that does not fit throws, so nothing after it
    /// runs.</summary>
    public void Apply(IDictionary<(string AppKey, string Kind, string Key), SeedDefinition> definitions, string? only = null)
    {
        foreach (var line in Lines.Where(l => only is null || l.Kind == only))
            if (!line.Apply(definitions))
                throw Wrong(Name, $"{line.Kind} {line.Key}{line.At}: {(line.Adds ? "it is there already, or its place is not" : "it is not there")}.");
    }

    /// <summary>The fingerprint of a file; the kind of line ends does not count.</summary>
    public static string ChecksumOf(string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.TrimStart('\uFEFF').Replace("\r\n", "\n"))));

    private static InvalidOperationException Wrong(string name, string why) => new($"The migration {name}: {why}");
}
