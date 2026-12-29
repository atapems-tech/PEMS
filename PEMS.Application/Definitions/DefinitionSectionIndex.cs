using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One stored row (model, module, flow, screen) with its published payload, as the index reads it.</summary>
public sealed record StoredContainer(string Kind, string Key, string AppKey, int Version, string PayloadJson, string? TitleJson,
    string? DescriptionJson = null);

/// <summary>A part a stored definition gives (a member, or its head), and the definition that holds it.</summary>
public sealed record HeldDefinition(PublishedDefinition Definition, string ContainerKind, string ContainerKey, string ContainerAppKey, string? DescriptionJson)
{
    /// <summary>The kind of the definition whose part it is: of the row, or of the one inside it (<see cref="Nest"/>).</summary>
    public string OwnerKind { get; init; } = ContainerKind;

    /// <summary>The part has the name of its row: the head of a model, screen or module.</summary>
    public bool SameRow => ContainerKind == Definition.Kind && ContainerKey == Definition.Key && ContainerAppKey == Definition.AppKey;
}

/// <summary>The definition tables hold the four kinds (model, module, flow, screen), and the engines ask for a part of one by (kind, key). This index answers
/// them: built from the published rows by <see cref="DefinitionSections.Expand"/>, the same rule the files use.</summary>
public sealed class DefinitionSectionIndex
{
    private readonly Dictionary<(string AppKey, string Kind, string Key), HeldDefinition> _held;
    private readonly HashSet<(string AppKey, string Kind, string Key)> _containers;

    private DefinitionSectionIndex(Dictionary<(string, string, string), HeldDefinition> held, HashSet<(string, string, string)> containers)
    {
        _held = held;
        _containers = containers;
    }

    /// <summary>Every part the given rows hold. Of two rows that hold one part the first by key gives it; a row of <paramref name="last"/> only when no
    /// other does.</summary>
    public static DefinitionSectionIndex Build(IEnumerable<StoredContainer> rows, IReadOnlySet<(string AppKey, string Kind, string Key)>? last = null)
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
            if (payload is null) continue;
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
                if (held.ContainsKey(id)) continue;
                var (title, description) = d.TextsIn(row.TitleJson, row.DescriptionJson);
                var owner = d.OwnerIn(row.Kind, row.Key);
                var published = new PublishedDefinition(d.Kind, d.Key, appKey, d.Version
                    ?? row.Version, d.PayloadJson, Hash(d.PayloadJson), title) { Module = modules.ModuleOf(owner.Kind, owner.Key),
                    Model = owner.Kind == DefinitionSections.Model ? owner.Key : null };
                held[id] = new HeldDefinition(published, row.Kind, row.Key, row.AppKey, description) { OwnerKind = owner.Kind };
            }
        }
        return new DefinitionSectionIndex(held, containers) { Pieces = pieces, Texts = texts };
    }

    public ModulePieces Pieces { get; private init; } = new();

    /// <summary>The engine texts the modules change (<c>settings.texts</c>), by key: English and Persian; the first module that names one wins.</summary>
    public IReadOnlyDictionary<string, (string? En, string? Fa)> Texts { get; private init; } = new Dictionary<string, (string?, string?)>();

    /// <summary>How many parts there are.</summary>
    public int Count => _held.Count;

    public IEnumerable<HeldDefinition> All => _held.Values;

    /// <summary>The part (<paramref name="kind"/>, <paramref name="key"/>) and the definition that holds it, or null.</summary>
    public HeldDefinition? Find(string kind, string key, string appKey = "core") => _held.GetValueOrDefault((appKey, kind, key));

    /// <summary>The place in the menu that shows a link of the menu definition <paramref name="payloadJson"/>: a container of another key has a place of
    /// another key.</summary>
    public HeldDefinition? MenuWith(string payloadJson, string appKey = "core")
    {
        var links = MenuSection.KeysOf(payloadJson);
        return _held.Values.Where(h => h.OwnerKind != DefinitionSections.Module && h.Definition is { Kind: MenuSection.Kind } menu && menu.AppKey == appKey)
            .OrderBy(h => h.Definition.Key, StringComparer.Ordinal).FirstOrDefault(h => MenuSection.KeysOf(h.Definition.PayloadJson).Overlaps(links));
    }

    public IReadOnlyList<PublishedDefinition> List(string kind, string appKey = "core")
        => _held.Values.Select(h => h.Definition).Where(d => d.Kind == kind && d.AppKey == appKey).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();

    /// <summary>The parts of <paramref name="kinds"/>, by kind and key.</summary>
    public IReadOnlyList<PublishedDefinition> OfKinds(IReadOnlyCollection<string> kinds)
        => _held.Values.Select(h => h.Definition).Where(d => kinds.Contains(d.Kind)).OrderBy(d => d.Kind, StringComparer.Ordinal)
            .ThenBy(d => d.Key, StringComparer.Ordinal).ToList();

    /// <summary>True when the row (<paramref name="kind"/>, <paramref name="key"/>) is one of those the index reads.</summary>
    public bool IsContainer(string kind, string key, string appKey = "core") => _containers.Contains((appKey, kind, key));

    private static string Hash(string payloadJson) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();
}
