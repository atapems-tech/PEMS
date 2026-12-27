using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// The definitions of the product as JSON files in the data layer (SCRUM-572, ADR-0014): <c>{folder}/{kind}/{appKey}/{key}.json</c>, each file the envelope
/// <c>{ kind, key, appKey, version, title: {fa, en}, payload }</c>. Every file is checked at load: the folder and the name agree with the envelope, the
/// kind is registered and validates the payload, and every translatable text carries both languages. A change to a file is picked up while the application
/// runs; a file that became invalid keeps its last good version and is listed in <see cref="Problems"/>. A start-up with an invalid file fails when
/// <see cref="DefinitionFileOptions.FailOnInvalid"/>.
/// SCRUM-1313: a file of a container kind (<c>model</c>, <c>flow</c>, <c>screen</c>, <c>module</c>) whose payload is sectioned gives every old definition
/// it holds under its old kind and key, and its own payload in today's flat shape (<see cref="DefinitionSections"/>); each is checked by its old kind. A
/// kind and key that two files hold is a problem (one owner).
/// </summary>
public sealed class FileDefinitionStore : IDefinitionStore, IDefinitionFiles, IDisposable
{
    private static readonly string[] Languages = ["fa", "en"];
    private static readonly Regex LanguageKey = new("^[a-z]{2}(-[A-Za-z]{2})?$", RegexOptions.Compiled);

    private readonly IReadOnlyDictionary<string, IDefinitionKind> _kinds;
    private readonly DefinitionLimits _limits;
    private readonly DefinitionOwnership _ownership;
    private readonly ILogger<FileDefinitionStore>? _log;
    private readonly string _folder;
    private readonly object _gate = new();
    private ModulePieces _pieces = new();   // what the modules of the folder share; read again with the files
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private volatile Snapshot _snapshot =
        new(new Dictionary<string, PublishedDefinition>(), [], [], new Dictionary<string, string?>(), new Dictionary<string, IReadOnlyList<string>>());
    private long _generation;

    // SCRUM-1313: Descriptions by key (the seeder ships them); FileKeys: the keys each file gave, so an invalid container keeps its last good definitions
    private sealed record Snapshot(IReadOnlyDictionary<string, PublishedDefinition> ByKey, IReadOnlyList<PublishedDefinition> All,
        IReadOnlyList<DefinitionFileProblem> Problems,
        IReadOnlyDictionary<string, string?> Descriptions, IReadOnlyDictionary<string, IReadOnlyList<string>> FileKeys);

    public FileDefinitionStore(IEnumerable<IDefinitionKind> kinds, DefinitionLimits limits, DefinitionFileOptions options,
        DefinitionOwnership? ownership = null, ILogger<FileDefinitionStore>? log = null)
    {
        _kinds = kinds.ToDictionary(k => k.Key, StringComparer.Ordinal);
        _limits = limits;
        _ownership = ownership ?? new DefinitionOwnership();
        _log = log;
        _folder = string.IsNullOrWhiteSpace(options.Folder) ? Path.Combine(AppContext.BaseDirectory, "definitions") : Path.GetFullPath(options.Folder);
        Reload();
        if (_snapshot.Problems.Count > 0 && options.FailOnInvalid)
            throw new InvalidOperationException("Invalid definition files in " + _folder + ": "
                + string.Join("; ", _snapshot.Problems.Take(500).Select(p => $"{p.File}{p.Pointer}: {p.Message}")));
        if (options.Watch && Directory.Exists(_folder)) StartWatching();
    }

    public IReadOnlyList<PublishedDefinition> All => _snapshot.All;
    public IReadOnlyList<DefinitionFileProblem> Problems => _snapshot.Problems;
    public long Generation => Interlocked.Read(ref _generation);
    public event Action? Reloaded;

    // SCRUM-1245: a file wins over the registered definition
    public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult(RegisteredDefinitions.Or(_snapshot.ByKey.TryGetValue(KeyOf(appKey, kind, key), out var d) ? d : null, kind, key, appKey));

    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult(RegisteredDefinitions.Merge(kind, appKey, _snapshot.All.Where(d => d.Kind == kind && d.AppKey == appKey).ToList()));

    private static string KeyOf(string appKey, string kind, string key) => appKey + "|" + kind + "|" + key;

    /// <summary>SCRUM-1313: the description (TranslatableText JSON) of a loaded definition: its file's, or the held definition's in its container; null
    /// when it has none.</summary>
    public string? DescriptionOf(string kind, string key, string appKey = "core") => _snapshot.Descriptions.GetValueOrDefault(KeyOf(appKey, kind, key));

    public void Reload()
    {
        lock (_gate)
        {
            var previous = _snapshot;
            var found = new Dictionary<string, PublishedDefinition>(StringComparer.Ordinal);
            var descriptions = new Dictionary<string, string?>(StringComparer.Ordinal);
            var fileKeys = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var owners = new Dictionary<(string Kind, string Key), string>();   // SCRUM-1313: one file or container per (kind, key)
            var problems = new List<DefinitionFileProblem>();
            var modules = new ModuleContents();
            _pieces = ShippedDefinitionFiles.Pieces(_folder);
            _pieces.Ship();
            if (Directory.Exists(_folder))
            {
                foreach (var file in Directory.EnumerateFiles(_folder, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(_folder, file).Replace('\\', '/');
                    var before = problems.Count;
                    var defs = Load(file, rel, problems, modules);
                    foreach (var (def, _) in defs)
                        if (!DefinitionSections.Claim(owners, def.AppKey + "|" + def.Kind, def.Key, rel, out var other))
                            problems.Add(new DefinitionFileProblem(rel, "",
                                $"The {def.Kind} '{def.Key}' is also in {other}; a definition has one file or container."));
                    if (problems.Count != before) continue;
                    fileKeys[rel] = defs.Select(d => KeyOf(d.Definition.AppKey, d.Definition.Kind, d.Definition.Key)).ToList();
                    foreach (var (def, description) in defs)
                    {
                        found[KeyOf(def.AppKey, def.Kind, def.Key)] = def;
                        descriptions[KeyOf(def.AppKey, def.Kind, def.Key)] = description;
                    }
                }
            }
            // a file that is invalid now keeps the last good version of the same key (SCRUM-1313: of every key the file gave)
            foreach (var p in problems)
            {
                IReadOnlyList<string> keys = previous.FileKeys.TryGetValue(p.File, out var given) ? given
                    : p.File.Split('/') is { Length: 3 } parts ? new[] { KeyOf(parts[1], parts[0], Path.GetFileNameWithoutExtension(parts[2])) }
                        : Array.Empty<string>();
                foreach (var key in keys)
                    if (!found.ContainsKey(key) && previous.ByKey.TryGetValue(key, out var good))
                    {
                        found[key] = good;
                        descriptions[key] = previous.Descriptions.GetValueOrDefault(key);
                        if (previous.FileKeys.TryGetValue(p.File, out var kept)) fileKeys[p.File] = kept;
                    }
            }
            // SCRUM-1417: what a container gives belongs to the module of the container; known once every module is read
            foreach (var (file, keys) in fileKeys)
                if (DefinitionSections.IsContainerKind(KindOf(file)))
                    foreach (var key in keys.Where(found.ContainsKey))
                        found[key] = found[key] with { Module = modules.ModuleOf(KindOf(file), Path.GetFileNameWithoutExtension(file)) };
            _snapshot = new Snapshot(found, found.Values.OrderBy(d => d.AppKey).ThenBy(d => d.Kind).ThenBy(d => d.Key).ToList(),
                problems, descriptions, fileKeys);
            Interlocked.Increment(ref _generation);
            foreach (var p in problems) _log?.LogWarning("Definition file {File}{Pointer}: {Message}", p.File, p.Pointer, p.Message);
        }
        Reloaded?.Invoke();
    }

    private IReadOnlyList<(PublishedDefinition Definition, string? Description)> Load(string path, string rel, List<DefinitionFileProblem> problems,
        ModuleContents modules)
    {
        void Bad(string pointer, string message) => problems.Add(new DefinitionFileProblem(rel, pointer, message));
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (IOException ex) { Bad("", "The file cannot be read: " + ex.Message); return []; }
        // SCRUM-1313: a container holds many definitions, so its file may be as large as all of them; each held payload is held to the limit below
        if (Encoding.UTF8.GetByteCount(text) > _limits.MaxPayloadBytes && !DefinitionSections.IsContainerKind(KindOf(rel)))
        {
            Bad("", $"The file is larger than {_limits.MaxPayloadBytes} bytes.");
            return [];
        }

        JsonObject? root;
        try { root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = _limits.MaxJsonDepth }) as JsonObject; }
        catch (JsonException ex) { Bad("", "Not valid JSON: " + ex.Message); return []; }
        if (root is null) { Bad("", "The file must be one JSON object."); return []; }

        string? Str(string name) => root[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
        var kind = Str("kind"); var key = Str("key"); var appKey = Str("appKey") ?? "core";
        if (string.IsNullOrWhiteSpace(kind)) { Bad("/kind", "kind is required."); return []; }
        if (string.IsNullOrWhiteSpace(key)) { Bad("/key", "key is required."); return []; }
        var parts = rel.Split('/');
        if (parts.Length != 3 || parts[0] != kind || parts[1] != appKey || Path.GetFileNameWithoutExtension(parts[2]) != key)
        { Bad("", $"The path must be {kind}/{appKey}/{key}.json."); return []; }
        // SCRUM-1313: a container is checked per definition it gives (below); any other file as before
        var sectioned = DefinitionSections.IsContainerKind(kind) && root["payload"] is JsonObject sections && DefinitionSections.IsSectioned(kind, sections);
        if (!sectioned && DefinitionSections.IsContainerKind(kind) && Encoding.UTF8.GetByteCount(text) > _limits.MaxPayloadBytes)
        {
            Bad("", $"The file is larger than {_limits.MaxPayloadBytes} bytes.");
            return [];
        }
        var handler = sectioned ? null : KindFor(kind, "/kind", Bad);
        if (!sectioned && handler is null) return [];
        // SCRUM-1003: never a one-language string
        if (root["title"] is not JsonObject) Bad("/title", "title is required as a text in fa and en ({ \"fa\": ..., \"en\": ... }).");
        if (root["payload"] is not JsonObject payload) { Bad("/payload", "payload must be an object."); return []; }
        foreach (var unknown in root.Select(p => p.Key)
            .Where(n => n is not ("kind" or "key" or "appKey" or "version" or "title" or "payload" or "description" or "$schema")))
            Bad("/" + unknown, $"\"{unknown}\" is not a property of the envelope.");
        var version = root["version"] is JsonValue vv && vv.TryGetValue<int>(out var n) && n > 0 ? n : 1;
        CheckTexts(root, "", Bad);
        var description = root["description"]?.ToJsonString();

        if (sectioned)
        {
            if (kind == DefinitionSections.Module) modules.Add(key, payload);
            return Held(new PublishedDefinition(kind, key, appKey, version, "", "", root["title"]?.ToJsonString()), payload, description, Bad);
        }

        var payloadJson = payload.ToJsonString();
        foreach (var e in handler!.Validate(payloadJson, _limits)) Bad("/payload" + e.Pointer, e.Message);
        return [(new PublishedDefinition(kind, key, appKey, version, payloadJson, Hash(payloadJson), root["title"]?.ToJsonString()), description)];
    }

    /// <summary>The check of a kind the files own; null, with the problem told, for any other.</summary>
    private IDefinitionKind? KindFor(string kind, string at, Action<string, string> bad)
    {
        if (_ownership.OwnerOf(kind) != DefinitionOwner.Files)
            bad(at, $"\"{kind}\" is owned by {_ownership.OwnerOf(kind).ToString().ToLowerInvariant()}, not by the files (one owner per kind).");
        else if (_kinds.TryGetValue(kind, out var handler)) return handler;
        else bad(at, $"\"{kind}\" is not a registered definition kind.");
        return null;
    }

    /// <summary>The definitions a sectioned container holds and its own flat payload; each is checked as a file of its own kind would be.</summary>
    private List<(PublishedDefinition, string?)> Held(PublishedDefinition file, JsonObject payload, string? description, Action<string, string> bad)
    {
        var container = DefinitionSections.Expand(file.Kind, file.Key, payload, _pieces);
        foreach (var e in container.Problems) bad("/payload" + e.Pointer, e.Message);
        var given = new List<(PublishedDefinition, string?)>();
        foreach (var held in container.Definitions)
        {
            var at = "/payload" + held.Pointer;
            if (KindFor(held.Kind, at, bad) is not { } handler) continue;
            if (Encoding.UTF8.GetByteCount(held.PayloadJson) > _limits.MaxPayloadBytes)
            {
                bad(at, $"The payload is larger than {_limits.MaxPayloadBytes} bytes.");
                continue;
            }
            foreach (var e in handler.Validate(held.PayloadJson, _limits)) bad("/payload" + held.At(e.Pointer), $"{held.Kind} '{held.Key}': {e.Message}");
            var (title, about) = held.TextsIn(file.TitleJson, description);
            given.Add((new PublishedDefinition(held.Kind, held.Key, held.AppKey ?? file.AppKey, held.Version ?? file.VersionNumber, held.PayloadJson,
                Hash(held.PayloadJson), title), about));
        }
        return given;
    }

    private static string Hash(string payloadJson) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();

    /// <summary>The kind folder of a file path relative to the folder ({kind}/{appKey}/{key}.json).</summary>
    private static string KindOf(string rel) => rel.Split('/')[0];

    /// <summary>A translatable text is an object whose keys are all language codes and whose values are all strings: it must carry both product languages,
    /// not empty. SCRUM-1002: a layout map such as col { "lg": 4 } (numbers) is not a text.</summary>
    /// <summary>The properties whose object is a map of names, never a translatable text (SCRUM-1026; the same list is NOT_TEXT_SUFFIXES of
    /// tools/module-guard/guard.py).</summary>
    private static readonly string[] NotText = ["/args", "/optionsArgs", "/options", "/map", "/match", "/values", "/compute", "/defaults", "/where", "/tones"];

    private static void CheckTexts(JsonNode? node, string pointer, Action<string, string> bad)
    {
        switch (node)
        {
            case JsonObject o:
                // the arguments of an operation (name to source, for example { "id": "field:id" }) and the name maps of the record engine (a createFrom
                // "map": { "id": "itemId" },
                // "match", "values" or its short form "compute", "defaults", a fixed "where", the "tones" of a binding) are not a translatable text even
                // when a name looks like a language code (SCRUM-1026);
                // SCRUM-1189: nor is anything inside a where (an operator object such as { "ne": "Closed" } or { "lt": "$now" }, the conditions of a "none"
                // test)
                if (o.Count > 0 && !NotText.Any(s => pointer.EndsWith(s, StringComparison.Ordinal)) && !pointer.Contains("/where/", StringComparison.Ordinal)
                    && o.All(p => LanguageKey.IsMatch(p.Key) && p.Value is JsonValue jv && jv.GetValueKind() == JsonValueKind.String))
                {
                    foreach (var lang in Languages)
                        if (!(o[lang] is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v)))
                            bad(pointer, $"The text has no \"{lang}\" translation.");
                    return;
                }
                foreach (var p in o) CheckTexts(p.Value, pointer + "/" + p.Key, bad);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) CheckTexts(a[i], pointer + "/" + i, bad);
                break;
        }
    }

    private void StartWatching()
    {
        _watcher = new FileSystemWatcher(_folder, "*.json") { IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.DirectoryName };
        _debounce = new Timer(_ => { try { Reload(); } catch (Exception ex) { _log?.LogError(ex, "Reloading the definition files failed."); } }, null,
            Timeout.Infinite, Timeout.Infinite);
        void Changed(object? s, FileSystemEventArgs e) => _debounce?.Change(300, Timeout.Infinite);
        _watcher.Changed += Changed; _watcher.Created += Changed; _watcher.Deleted += Changed; _watcher.Renamed += (s, e) => Changed(s, e);
        _watcher.EnableRaisingEvents = true;
    }

    public void Dispose() { _watcher?.Dispose(); _debounce?.Dispose(); }
}
