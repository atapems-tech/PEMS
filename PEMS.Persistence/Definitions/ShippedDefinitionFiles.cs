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

    /// <summary>It belongs to what the program itself shows: a screen or a layout marked <c>program</c>.</summary>
    public bool Program { get; init; }
}

/// <summary>Reads the parts of the shipped package folder (<c>{kind}/{appKey}/{key}.json</c>, changed by the migration files beside it) by kind and key,
/// through the same <see cref="DefinitionSections"/> as the loader. Nothing is checked here (the seeder checks the package); a file that is not valid JSON is
/// skipped.</summary>
public static class ShippedDefinitionFiles
{
    private sealed record Index(string Stamp, IReadOnlyList<ShippedFileDefinition> Items);
    private static readonly ConcurrentDictionary<string, Index> Indexes = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ShippedFileDefinition> OfKind(string folder, string kind, string appKey = "core")
        => Held(folder).Where(d => d.Kind == kind && d.AppKey == appKey).ToList();

    /// <summary>The pieces the modules of the folder share with their containers.</summary>
    public static ModulePieces Pieces(string folder)
    {
        var pieces = new ModulePieces();
        foreach (var (file, envelope) in Envelopes(folder, DefinitionSections.Module))
            if (envelope["payload"] is JsonObject payload) pieces.Add(Path.GetFileNameWithoutExtension(file), payload);
        return pieces;
    }

    /// <summary>The definitions of the folder as the migration files leave them, in the order of their files; <paramref name="only"/>: those of one
    /// kind.</summary>
    public static IReadOnlyList<SeedDefinition> Envelopes(string folder, string? only = null)
    {
        var found = new Dictionary<(string, string, string), SeedDefinition>();
        foreach (var file in Files(folder, only))
            if (Read(file) is { } envelope && Word(envelope["kind"]) is { } kind)
                found[(Word(envelope["appKey"]) ?? "core", kind, Word(envelope["key"]) ?? Path.GetFileNameWithoutExtension(file))] = new(file, envelope);
        foreach (var migration in DefinitionMigrations.Of(folder)) migration.Apply(found, only);
        return found.Values.OrderBy(d => d.File, StringComparer.Ordinal).ToList();
    }

    private static List<string> Files(string folder, string? only = null)
        => DefinitionSections.ContainerKinds.Where(k => only is null || k == only).Select(k => Path.Combine(folder, k)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.json", SearchOption.AllDirectories)).OrderBy(f => f, StringComparer.Ordinal).ToList();

    /// <summary>The definition an envelope holds, for the definition tables; null when it has no kind, key or payload.</summary>
    public static ShippedDefinition? Shipped(JsonObject envelope)
        => envelope["payload"] is JsonObject payload && Word(envelope["kind"]) is { } kind && Word(envelope["key"]) is { } key
            ? new(kind, key, Word(envelope["appKey"]) ?? "core", envelope["title"]?.ToJsonString() ?? "{}", envelope["description"]?.ToJsonString(), payload.ToJsonString())
            : null;

    public static JsonObject EnvelopeOf(ShippedDefinition d) => new()
    {
        ["kind"] = d.Kind, ["key"] = d.Key, ["appKey"] = d.AppKey, ["title"] = JsonNode.Parse(d.TitleJson),
        ["description"] = d.DescriptionJson is null ? null : JsonNode.Parse(d.DescriptionJson), ["payload"] = JsonNode.Parse(d.PayloadJson),
    };

    /// <summary>Every part the files of the folder give, read again when a file changes.</summary>
    public static IReadOnlyList<ShippedFileDefinition> Held(string folder)
    {
        var files = Files(folder).Concat(DefinitionMigrations.Files(folder)).ToList();
        var stamp = files.Count + ":" + (files.Count == 0 ? 0 : files.Max(f => File.GetLastWriteTimeUtc(f).Ticks));
        var full = Path.GetFullPath(folder);
        if (Indexes.TryGetValue(full, out var index) && index.Stamp == stamp) return index.Items;
        var items = new List<ShippedFileDefinition>();
        var pieces = Pieces(folder);
        foreach (var (file, envelope) in Envelopes(folder)) items.AddRange(Parts(file, envelope, pieces));
        Indexes[full] = new Index(stamp, items);
        return items;
    }

    /// <summary>The parts one definition gives, its head among them.</summary>
    public static IReadOnlyList<ShippedFileDefinition> Parts(string file, JsonObject envelope, ModulePieces pieces)
    {
        if (envelope["payload"] is not JsonObject payload || Word(envelope["kind"]) is not { } kind) return [];
        var items = new List<ShippedFileDefinition>();
        var key = Word(envelope["key"]) ?? Path.GetFileNameWithoutExtension(file);
        var program = ReadOnlyParts.OfProgram(kind, payload).Select(at => at + "/").ToList();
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
            items.Add(new(held.Kind, held.Key, held.AppKey ?? appKey, file, made) { Program = program.Any(at => (held.Place + "/").StartsWith(at, StringComparison.Ordinal)) });
        }
        return items;
    }

    private static JsonObject? Read(string file)
    {
        try { return JsonNode.Parse(System.IO.File.ReadAllText(file, Encoding.UTF8)) as JsonObject; }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }
}
