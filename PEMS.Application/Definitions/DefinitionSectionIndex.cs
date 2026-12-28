using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One stored row of a container kind (model, flow, screen, module) with its published payload, as the index reads it.</summary>
public sealed record StoredContainer(string Kind, string Key, string AppKey, int Version, string PayloadJson, string? TitleJson,
    string? DescriptionJson = null);

/// <summary>An old definition a stored container gives (a member, or the head under its old kind and key), and the container that holds it.</summary>
public sealed record HeldDefinition(PublishedDefinition Definition, string ContainerKind, string ContainerKey, string ContainerAppKey, string? DescriptionJson)
{
    /// <summary>The holder's (kind, key) is the old (kind, key) itself: a model, screen or module whose head kept its key (the row is both).</summary>
    public bool SameRow => ContainerKind == Definition.Kind && ContainerKey == Definition.Key && ContainerAppKey == Definition.AppKey;
}

/// <summary>The definition tables hold the four kinds (model, flow, screen, module) as the stored source of truth, and the engines keep asking for the old
/// (kind, key). This index answers them: built from the published container rows by the section loader (<see cref="DefinitionSections.Expand"/>), the same rule
/// the files use, so a page, a form, a record type or a workflow is served from the container that holds it.</summary>
public sealed class DefinitionSectionIndex
{
    private readonly Dictionary<(string AppKey, string Kind, string Key), HeldDefinition> _held;
    private readonly HashSet<(string AppKey, string Kind, string Key)> _containers;

    private DefinitionSectionIndex(Dictionary<(string, string, string), HeldDefinition> held, HashSet<(string, string, string)> containers)
    {
        _held = held;
        _containers = containers;
    }

    /// <summary>Every old definition the given rows hold; rows of other kinds and rows that are not sectioned are skipped. Of two rows that hold one
    /// definition the first by key gives it; a row of <paramref name="last"/> only when no other does.</summary>
    public static DefinitionSectionIndex Build(IEnumerable<StoredContainer> rows, IReadOnlySet<(string AppKey, string Kind, string Key)>? ownRows = null,
        IReadOnlySet<(string AppKey, string Kind, string Key)>? last = null)
    {
        var held = new Dictionary<(string, string, string), HeldDefinition>();
        var containers = new HashSet<(string, string, string)>();
        var read = new List<(StoredContainer Row, JsonObject Payload)>();
        var (modules, pieces) = (new ModuleContents(), new ModulePieces());
        var texts = new Dictionary<string, (string?, string?)>(StringComparer.Ordinal);
        foreach (var row in rows.Where(r => DefinitionSections.IsContainerKind(r.Kind))
                     .OrderBy(r => last?.Contains((r.AppKey, r.Kind, r.Key)) == true).ThenBy(r => r.Kind, StringComparer.Ordinal)
                     .ThenBy(r => r.AppKey, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal))
        {
            JsonObject? payload;
            try { payload = JsonNode.Parse(row.PayloadJson) as JsonObject; }
            catch (JsonException) { continue; }
            if (payload is null || !DefinitionSections.IsSectioned(row.Kind, payload)) continue;
            if (row.Kind == DefinitionSections.Module)
            {
                modules.Add(row.Key, payload);
                pieces.Add(row.Key, payload);
                foreach (var (name, text) in (payload["settings"] as JsonObject)?[ModuleSettings.Texts] as JsonObject ?? [])
                    if (text is JsonObject both) texts.TryAdd(name, (Str(both["en"]), Str(both["fa"])));
            }
            read.Add((row, payload));
        }
        foreach (var (row, payload) in read)
        {
            containers.Add((row.AppKey, row.Kind, row.Key));
            var given = DefinitionSections.Expand(row.Kind, row.Key, payload, pieces).Definitions;
            // a stored screen whose pages another container serves now gives no menu place either: that one has it, and the link would stand twice
            var pages = row.Kind == DefinitionSections.Screen ? given.Where(d => d.Kind == "page").ToList() : [];
            var moved = pages.Count > 0 && pages.All(d => held.ContainsKey((d.AppKey ?? row.AppKey, d.Kind, d.Key)));
            foreach (var d in given.Where(d => !moved || d.Kind != MenuSection.Kind))
            {
                var appKey = d.AppKey ?? row.AppKey;
                var id = (appKey, d.Kind, d.Key);
                if (held.ContainsKey(id) || ownRows?.Contains(id) == true) continue;
                var (title, description) = d.TextsIn(row.TitleJson, row.DescriptionJson);
                var published = new PublishedDefinition(d.Kind, d.Key, appKey, d.Version
                    ?? row.Version, d.PayloadJson, Hash(d.PayloadJson), title) { Module = modules.ModuleOf(row.Kind, row.Key) };
                held[id] = new HeldDefinition(published, row.Kind, row.Key, row.AppKey, description);
            }
        }
        return new DefinitionSectionIndex(held, containers) { Pieces = pieces, Texts = texts };
    }

    public ModulePieces Pieces { get; private init; } = new();

    /// <summary>The engine texts the modules change (<c>settings.texts</c>), by key: English and Persian; the first module that names one wins.</summary>
    public IReadOnlyDictionary<string, (string? En, string? Fa)> Texts { get; private init; } = new Dictionary<string, (string?, string?)>();

    /// <summary>How many old definitions the containers give.</summary>
    public int Count => _held.Count;

    /// <summary>Every old definition the containers give.</summary>
    public IEnumerable<HeldDefinition> All => _held.Values;

    /// <summary>The old definition (<paramref name="kind"/>, <paramref name="key"/>) and its container, or null when no stored container holds it.</summary>
    public HeldDefinition? Find(string kind, string key, string appKey = "core") => _held.GetValueOrDefault((appKey, kind, key));

    /// <summary>The place in the menu that shows a link of the menu definition <paramref name="payloadJson"/>: a container of another key has a place of
    /// another key.</summary>
    public HeldDefinition? MenuWith(string payloadJson, string appKey = "core")
    {
        var links = MenuSection.KeysOf(payloadJson);
        return _held.Values.Where(h => h.ContainerKind != DefinitionSections.Module && h.Definition is { Kind: MenuSection.Kind } menu && menu.AppKey == appKey)
            .OrderBy(h => h.Definition.Key, StringComparer.Ordinal).FirstOrDefault(h => MenuSection.KeysOf(h.Definition.PayloadJson).Overlaps(links));
    }

    /// <summary>Every old definition of <paramref name="kind"/> the containers give, by key.</summary>
    public IReadOnlyList<PublishedDefinition> List(string kind, string appKey = "core")
        => _held.Values.Select(h => h.Definition).Where(d => d.Kind == kind && d.AppKey == appKey).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();

    /// <summary>True when the row (<paramref name="kind"/>, <paramref name="key"/>) is a sectioned container (it serves the definitions it gives, never
    /// itself).</summary>
    public bool IsContainer(string kind, string key, string appKey = "core") => _containers.Contains((appKey, kind, key));

    private static string Hash(string payloadJson) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();
}
