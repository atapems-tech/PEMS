using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Definitions;

/// <summary>The definitions of the product as JSON files in the data layer (ADR-0014): <c>{folder}/{kind}/{appKey}/{key}.json</c>, each file the envelope
/// <c>{ kind, key, appKey, version, title: {fa, en}, payload }</c>. Every file is checked at load: the folder and the name agree with the envelope, every part
/// is checked by its kind, and every translatable text carries both languages. An invalid file stops the install (<see
/// cref="DefinitionFileOptions.FailOnInvalid"/>) or is listed in <see cref="Problems"/>. Only the installer and the tests read through it. A file gives every part it holds and its head by kind and key (<see cref="DefinitionSections"/>). A part
/// that two files hold is a problem.</summary>
public sealed class FileDefinitionStore : IDefinitionStore
{
    private static readonly string[] Languages = ["fa", "en"];

    private readonly IReadOnlyDictionary<string, IDefinitionPart> _kinds;
    private readonly DefinitionLimits _limits;
    private readonly ILogger<FileDefinitionStore>? _log;
    private readonly string _folder;
    private ModulePieces _pieces = new();   // what the modules of the folder share; read again with the files
    private readonly Dictionary<string, PublishedDefinition> _found = new(StringComparer.Ordinal);
    private readonly List<DefinitionFileProblem> _problems = [];

    public FileDefinitionStore(IEnumerable<IDefinitionPart> kinds, DefinitionLimits limits, DefinitionFileOptions options,
        ILogger<FileDefinitionStore>? log = null)
    {
        _kinds = kinds.ToDictionary(k => k.Key, StringComparer.Ordinal);
        _limits = limits;
        _log = log;
        _folder = string.IsNullOrWhiteSpace(options.Folder) ? Path.Combine(AppContext.BaseDirectory, "definitions") : Path.GetFullPath(options.Folder);
        Read();
        if (_problems.Count > 0 && options.FailOnInvalid)
            throw new InvalidOperationException("Invalid definition files in " + _folder + ": "
                + string.Join("; ", _problems.Take(500).Select(p => $"{p.File}{p.Pointer}: {p.Message}")));
    }

    public IReadOnlyList<PublishedDefinition> All { get; private set; } = [];
    public IReadOnlyList<DefinitionFileProblem> Problems => _problems;

    public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult(_found.GetValueOrDefault(KeyOf(appKey, kind, key)));

    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<PublishedDefinition>>(All.Where(d => d.Kind == kind && d.AppKey == appKey).ToList());

    private static string KeyOf(string appKey, string kind, string key) => appKey + "|" + kind + "|" + key;

    private void Read()
    {
        var fileKeys = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var owners = new Dictionary<(string Kind, string Key), string>();   // one file or container per (kind, key)
        var modules = new ModuleContents();
        _pieces = ShippedDefinitionFiles.Pieces(_folder);
        _pieces.Ship();
        foreach (var (rel, root) in Changed(Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.json", SearchOption.AllDirectories) : []))
        {
            var before = _problems.Count;
            var defs = Load(root, rel, modules);
            foreach (var def in defs)
                if (!DefinitionSections.Claim(owners, def.AppKey + "|" + def.Kind, def.Key, rel, out var other))
                    _problems.Add(new DefinitionFileProblem(rel, "", $"The {def.Kind} '{def.Key}' is also in {other}; a definition has one file or container."));
            if (_problems.Count != before) continue;
            fileKeys[rel] = defs.Select(d => KeyOf(d.AppKey, d.Kind, d.Key)).ToList();
            foreach (var def in defs) _found[KeyOf(def.AppKey, def.Kind, def.Key)] = def;
        }
        // What a file gives belongs to the module of the file; known once every module is read
        foreach (var (file, keys) in fileKeys)
            foreach (var key in keys)
                _found[key] = _found[key] with { Module = _found[key].Kind == DefinitionSections.Flow ? modules.ModuleOf(DefinitionSections.Flow, _found[key].Key)
                    : modules.ModuleOf(KindOf(file), Path.GetFileNameWithoutExtension(file)) };
        All = _found.Values.OrderBy(d => d.AppKey).ThenBy(d => d.Kind).ThenBy(d => d.Key).ToList();
        foreach (var p in _problems) _log?.LogWarning("Definition file {File}{Pointer}: {Message}", p.File, p.Pointer, p.Message);
    }

    /// <summary>The files as the migration files beside the folder leave them.</summary>
    private IReadOnlyList<SeedDefinition> Changed(IEnumerable<string> files)
    {
        var found = new Dictionary<(string, string, string), SeedDefinition>();
        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(_folder, file).Replace('\\', '/');
            if (Envelope(file, rel) is { } root) found[(Str(root["appKey"]) ?? "core", Str(root["kind"])!, Str(root["key"])!)] = new(rel, root);
        }
        foreach (var migration in DefinitionMigrations.Of(_folder)) migration.Apply(found);
        return found.Values.OrderBy(d => d.File, StringComparer.Ordinal).ToList();
    }

    /// <summary>What a file says, when it stands at the place of its kind and key; else null, with the problem told.</summary>
    private JsonObject? Envelope(string path, string rel)
    {
        JsonObject? Bad(string pointer, string message) { _problems.Add(new DefinitionFileProblem(rel, pointer, message)); return null; }
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (IOException ex) { return Bad("", "The file cannot be read: " + ex.Message); }
        JsonObject? root;
        try { root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = _limits.MaxJsonDepth }) as JsonObject; }
        catch (JsonException ex) { return Bad("", "Not valid JSON: " + ex.Message); }
        if (root is null) return Bad("", "The file must be one JSON object.");

        var kind = Str(root["kind"]); var key = Str(root["key"]); var appKey = Str(root["appKey"]) ?? "core";
        if (string.IsNullOrWhiteSpace(kind)) return Bad("/kind", "kind is required.");
        if (string.IsNullOrWhiteSpace(key)) return Bad("/key", "key is required.");
        var parts = rel.Split('/');
        return parts.Length == 3 && parts[0] == kind && parts[1] == appKey && Path.GetFileNameWithoutExtension(parts[2]) == key ? root
            : Bad("", $"The path must be {kind}/{appKey}/{key}.json.");
    }

    private IReadOnlyList<PublishedDefinition> Load(JsonObject root, string rel, ModuleContents modules)
    {
        void Bad(string pointer, string message) => _problems.Add(new DefinitionFileProblem(rel, pointer, message));
        var (kind, key, appKey) = (Str(root["kind"])!, Str(root["key"])!, Str(root["appKey"]) ?? "core");
        if (!DefinitionSections.IsContainerKind(kind))
        { Bad("/kind", $"\"{kind}\" is not a kind of definition ({string.Join(", ", DefinitionSections.ContainerKinds)})."); return []; }
        // Never a one-language string
        if (root["title"] is not JsonObject) Bad("/title", "title is required as a text in fa and en ({ \"fa\": ..., \"en\": ... }).");
        if (root["payload"] is not JsonObject payload) { Bad("/payload", "payload must be an object."); return []; }
        foreach (var unknown in root.Select(p => p.Key)
            .Where(n => n is not ("kind" or "key" or "appKey" or "version" or "title" or "payload" or "description" or "$schema")))
            Bad("/" + unknown, $"\"{unknown}\" is not a property of the envelope.");
        var version = WholeNumber(root["version"]) is { } n and > 0 ? n : 1;
        CheckTexts(root, "", Bad);

        if (kind == DefinitionSections.Module) modules.Add(key, payload);
        return Held(new PublishedDefinition(kind, key, appKey, version, "", "", root["title"]?.ToJsonString()), payload, Bad);
    }

    /// <summary>The parts of a file, each checked by the check of its kind and held to the size limit.</summary>
    private List<PublishedDefinition> Held(PublishedDefinition file, JsonObject payload, Action<string, string> bad)
    {
        var container = DefinitionSections.Expand(file.Kind, file.Key, payload, _pieces);
        foreach (var e in container.Problems) bad("/payload" + e.Pointer, e.Message);
        var given = new List<PublishedDefinition>();
        foreach (var held in container.Definitions)
        {
            var at = "/payload" + held.Place;
            if (!_kinds.TryGetValue(held.Kind, out var handler)) { bad(at, $"\"{held.Kind}\" is not a registered part of a definition."); continue; }
            if (Encoding.UTF8.GetByteCount(held.PayloadJson) > _limits.MaxPayloadBytes)
            {
                bad(at, $"The payload is larger than {_limits.MaxPayloadBytes} bytes.");
                continue;
            }
            foreach (var e in handler.Validate(held.PayloadJson, _limits)) bad("/payload" + held.At(e.Pointer), $"{held.Kind} '{held.Key}': {e.Message}");
            given.Add(new PublishedDefinition(held.Kind, held.Key, held.AppKey ?? file.AppKey, held.Version ?? file.VersionNumber, held.PayloadJson,
                DefinitionSectionIndex.Hash(held.PayloadJson), held.TextsIn(file.TitleJson, null).Title)
                { Model = held.OwnerIn(file.Kind, file.Key) is (DefinitionSections.Model, var model) ? model : null });
        }
        return given;
    }

    private static string KindOf(string rel) => rel.Split('/')[0];

    /// <summary>A text carries both product languages, not empty.</summary>
    private static void CheckTexts(JsonNode? node, string pointer, Action<string, string> bad)
    {
        switch (node)
        {
            case JsonObject o:
                if (DefinitionValueTypes.IsTexts(o))
                {
                    foreach (var lang in Languages)
                        if (string.IsNullOrWhiteSpace((string?)o[lang])) bad(pointer, $"The text has no \"{lang}\" translation.");
                    return;
                }
                foreach (var p in o) CheckTexts(p.Value, pointer + "/" + p.Key, bad);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) CheckTexts(a[i], pointer + "/" + i, bad);
                break;
        }
    }
}
