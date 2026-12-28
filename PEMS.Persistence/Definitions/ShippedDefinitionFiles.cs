using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Definitions;

/// <summary>One part of the shipped package: <see cref="Envelope"/> is <c>{ kind, key, appKey, version, title, description, payload }</c>, with the texts and
/// the version of its file where it says none; <see cref="File"/> is the file it is in.</summary>
public sealed record ShippedFileDefinition(string Kind, string Key, string AppKey, string File, JsonObject Envelope)
{
    public JsonObject Payload => Envelope["payload"] as JsonObject ?? [];
    public string PayloadJson => Payload.ToJsonString();
}

/// <summary>Reads the parts of the shipped package folder (<c>{kind}/{appKey}/{key}.json</c>) by kind and key, through the same
/// <see cref="DefinitionSections"/> as the loader. Nothing is checked here (the seeder checks the package); a file that is not valid JSON is skipped.</summary>
public static class ShippedDefinitionFiles
{
    private sealed record Index(string Stamp, IReadOnlyList<ShippedFileDefinition> Items);
    private static readonly ConcurrentDictionary<string, Index> Indexes = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ShippedFileDefinition> OfKind(string folder, string kind, string appKey = "core")
        => Held(folder).Where(d => d.Kind == kind && d.AppKey == appKey).ToList();

    /// <summary>The definition of <paramref name="kind"/> and <paramref name="key"/>, or null when the package has none.</summary>
    public static ShippedFileDefinition? Find(string folder, string kind, string key, string appKey = "core")
        => Held(folder).FirstOrDefault(d => d.Kind == kind && d.Key == key && d.AppKey == appKey);

    /// <summary>The pieces the modules of the folder share with their containers.</summary>
    public static ModulePieces Pieces(string folder)
    {
        var pieces = new ModulePieces();
        var modules = Path.Combine(folder, DefinitionSections.Module);
        foreach (var file in Directory.Exists(modules) ? Directory.EnumerateFiles(modules, "*.json", SearchOption.AllDirectories) : [])
            if (Read(file)?["payload"] is JsonObject payload) pieces.Add(Path.GetFileNameWithoutExtension(file), payload);
        return pieces;
    }

    /// <summary>Every part the files of the folder give, read again when a file changes.</summary>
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
            if (Read(file) is not { } envelope || envelope["payload"] is not JsonObject payload || Word(envelope["kind"]) is not { } kind) continue;
            var key = Word(envelope["key"]) ?? Path.GetFileNameWithoutExtension(file);
            var appKey = Word(envelope["appKey"]) ?? "core";
            var container = DefinitionSections.Expand(kind, key, payload, pieces);
            foreach (var held in container.Definitions)
            {
                var (title, description) = held.TextsIn(envelope["title"]?.ToJsonString(), envelope["description"]?.ToJsonString());
                var made = new JsonObject
                {
                    ["kind"] = held.Kind, ["key"] = held.Key, ["appKey"] = held.AppKey ?? appKey,
                    ["version"] = held.Version ?? (WholeNumber(envelope["version"]) is { } n and > 0 ? n : 1),
                    ["title"] = title is null ? null : JsonNode.Parse(title),
                };
                if (description is not null) made["description"] = JsonNode.Parse(description);
                made["payload"] = JsonNode.Parse(held.PayloadJson);
                items.Add(new(held.Kind, held.Key, held.AppKey ?? appKey, file, made));
            }
        }
        Indexes[full] = new Index(stamp, items);
        return items;
    }

    /// <summary>The text of a shipped part as a file of its own would read (indented, the Persian letters as they are).</summary>
    public static string Text(ShippedFileDefinition definition) => definition.Envelope.ToJsonString(Indented);

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonObject? Read(string file)
    {
        try { return JsonNode.Parse(System.IO.File.ReadAllText(file, Encoding.UTF8)) as JsonObject; }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }
}
