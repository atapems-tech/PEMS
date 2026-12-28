using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// One definition of the shipped package as its own file would carry it: <see cref="Envelope"/> is <c>{ kind, key, appKey, version, title, description,
/// payload }</c>. For a definition held in a container it is made from the container (the held definition's title, description and version, the container's
/// otherwise); <see cref="File"/> is the file it is in.
/// </summary>
/// <param name="Held">True when the definition is made from a container, false when it is its own file.</param>
public sealed record ShippedFileDefinition(string Kind, string Key, string AppKey, string File, JsonObject Envelope, bool Held = false)
{
    public JsonObject Payload => Envelope["payload"] as JsonObject ?? [];
    public string PayloadJson => Payload.ToJsonString();
}

/// <summary>
/// SCRUM-1313: reads the shipped package folder (<c>{kind}/{appKey}/{key}.json</c>) by old kind and key, whether the definition is still its own file or is
/// held in a sectioned container
/// (<c>model</c>, <c>flow</c>, <c>screen</c>, <c>module</c>), through the same <see cref="DefinitionSections"/> as the loader. Nothing is checked here (the
/// seeder's loader checks the package); a file that is not valid JSON is skipped. The readers of single shipped definitions (reference data, the admin
/// module's bootstrap models, the tests) use it, so they keep working when the old kind folders go.
/// </summary>
public static class ShippedDefinitionFiles
{
    private sealed record Index(string Stamp, IReadOnlyList<ShippedFileDefinition> Items);
    private static readonly ConcurrentDictionary<string, Index> Indexes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every definition of <paramref name="kind"/>: its own files (a flat file of a container kind included) and the ones containers hold or
    /// flatten to it.</summary>
    public static IReadOnlyList<ShippedFileDefinition> OfKind(string folder, string kind, string appKey = "core")
    {
        var found = new List<ShippedFileDefinition>();
        var dir = Path.Combine(folder, kind, appKey);
        if (Directory.Exists(dir))
            foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
                if (Read(file) is { } envelope && !IsSectioned(envelope))
                    found.Add(new(kind, Path.GetFileNameWithoutExtension(file), appKey, file, envelope));
        found.AddRange(Held(folder).Where(d => d.Kind == kind && d.AppKey == appKey));
        return found;
    }

    /// <summary>The definition of <paramref name="kind"/> and <paramref name="key"/>, or null when the package has none.</summary>
    public static ShippedFileDefinition? Find(string folder, string kind, string key, string appKey = "core")
    {
        var path = Path.Combine(folder, kind, appKey, key + ".json");
        if (File.Exists(path) && Read(path) is { } envelope && !IsSectioned(envelope)) return new(kind, key, appKey, path, envelope);
        return Held(folder).FirstOrDefault(d => d.Kind == kind && d.Key == key && d.AppKey == appKey);
    }

    /// <summary>The pieces the modules of the folder share with their containers.</summary>
    public static ModulePieces Pieces(string folder)
    {
        var pieces = new ModulePieces();
        var modules = Path.Combine(folder, DefinitionSections.Module);
        foreach (var file in Directory.Exists(modules) ? Directory.EnumerateFiles(modules, "*.json", SearchOption.AllDirectories) : [])
            if (Read(file)?["payload"] is JsonObject payload) pieces.Add(Path.GetFileNameWithoutExtension(file), payload);
        return pieces;
    }

    /// <summary>The definitions the sectioned containers of the folder give, read again when a container file changes.</summary>
    public static IReadOnlyList<ShippedFileDefinition> Held(string folder)
    {
        var files = DefinitionSections.ContainerKinds.Select(k => Path.Combine(folder, k)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.json", SearchOption.AllDirectories)).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var stamp = files.Count + ":" + (files.Count == 0 ? 0 : files.Max(f => File.GetLastWriteTimeUtc(f).Ticks));
        var full = Path.GetFullPath(folder);
        if (Indexes.TryGetValue(full, out var index) && index.Stamp == stamp) return index.Items;
        var items = new List<ShippedFileDefinition>();
        var pieces = Pieces(folder);
        foreach (var file in files)
        {
            if (Read(file) is not { } envelope || !IsSectioned(envelope)) continue;
            var kind = Str(envelope["kind"])!;
            var key = Str(envelope["key"]) ?? Path.GetFileNameWithoutExtension(file);
            var appKey = Str(envelope["appKey"]) ?? "core";
            var container = DefinitionSections.Expand(kind, key, (JsonObject)envelope["payload"]!, pieces);
            foreach (var held in container.Definitions)
            {
                var (title, description) = held.TextsIn(envelope["title"]?.ToJsonString(), envelope["description"]?.ToJsonString());
                var made = new JsonObject
                {
                    ["kind"] = held.Kind, ["key"] = held.Key, ["appKey"] = held.AppKey ?? appKey,
                    ["version"] = held.Version ?? (envelope["version"] is JsonValue v && v.TryGetValue<int>(out var n) && n > 0 ? n : 1),
                    ["title"] = title is null ? null : JsonNode.Parse(title),
                };
                if (description is not null) made["description"] = JsonNode.Parse(description);
                made["payload"] = JsonNode.Parse(held.PayloadJson);
                items.Add(new(held.Kind, held.Key, held.AppKey ?? appKey, file, made, Held: true));
            }
        }
        Indexes[full] = new Index(stamp, items);
        return items;
    }

    /// <summary>The text of a shipped definition as its own file would read (indented, the Persian letters as they are): the file itself while it is one,
    /// made from its container otherwise.</summary>
    public static string Text(ShippedFileDefinition definition)
        => !definition.Held && System.IO.File.Exists(definition.File)
            ? System.IO.File.ReadAllText(definition.File, Encoding.UTF8)
            : definition.Envelope.ToJsonString(Indented);

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static bool IsSectioned(JsonObject envelope)
        => Str(envelope["kind"]) is { } kind && DefinitionSections.IsContainerKind(kind) && envelope["payload"] is JsonObject payload
            && DefinitionSections.IsSectioned(kind, payload);

    private static JsonObject? Read(string file)
    {
        try { return JsonNode.Parse(System.IO.File.ReadAllText(file, Encoding.UTF8)) as JsonObject; }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
