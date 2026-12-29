using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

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
    private readonly Dictionary<(string AppKey, string Kind, string Key), HeldDefinition> _whole;
    private readonly HashSet<(string AppKey, string Kind, string Key)> _containers;

    private DefinitionSectionIndex(Dictionary<(string, string, string), HeldDefinition> held, Dictionary<(string, string, string), HeldDefinition> whole,
        HashSet<(string, string, string)> containers)
    {
        _held = held;
        _whole = whole;
        _containers = containers;
    }

    /// <summary>Every part the given rows hold. Of two rows that hold one part the first by key gives it; a row of <paramref name="last"/> only when no
    /// other does.</summary>
    public static DefinitionSectionIndex Build(IEnumerable<StoredContainer> rows, IReadOnlySet<(string AppKey, string Kind, string Key)>? last = null)
    {
        var held = new Dictionary<(string, string, string), HeldDefinition>();
        var whole = new Dictionary<(string, string, string), HeldDefinition>();
        var containers = new HashSet<(string, string, string)>();
        var read = new List<StoredContainer>();
        var (modules, pieces) = (new ModuleContents(), new ModulePieces());
        var texts = new Dictionary<string, (string?, string?)>(StringComparer.Ordinal);
        foreach (var row in rows.Where(r => DefinitionSections.IsContainerKind(r.Kind))
                     .OrderBy(r => last?.Contains((r.AppKey, r.Kind, r.Key)) == true).ThenBy(r => r.Kind, StringComparer.Ordinal)
                     .ThenBy(r => r.AppKey, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal))
        {
            read.Add(row);
            if (row.Kind == DefinitionSections.Module && Payload(row) is { } payload)
            {
                modules.Add(row.Key, payload);
                pieces.Add(row.Key, payload);
                foreach (var (name, text) in (payload["settings"] as JsonObject)?[ModuleSettings.Texts] as JsonObject ?? [])
                    if (text is JsonObject both) texts.TryAdd(name, (Str(both["en"]), Str(both["fa"])));
            }
        }
        var parts = new ExpandedRows(pieces);
        foreach (var row in read)
        {
            if (parts.Of(row) is not { } given) continue;
            containers.Add((row.AppKey, row.Kind, row.Key));
            // a stored screen whose pages another container serves now gives no menu place either: that one has it, and the link would stand twice
            var pages = row.Kind == DefinitionSections.Screen ? given.Where(g => g.Part.Kind == "page").Select(g => g.Part).ToList() : [];
            var moved = pages.Count > 0 && pages.All(d => held.ContainsKey((d.AppKey ?? row.AppKey, d.Kind, d.Key)));
            foreach (var (d, hash) in given.Where(g => !moved || g.Part.Kind != MenuSection.Kind))
            {
                var appKey = d.AppKey ?? row.AppKey;
                var id = (appKey, d.Kind, d.Key);
                if (held.ContainsKey(id)) continue;
                var (title, description) = d.TextsIn(row.TitleJson, row.DescriptionJson);
                var owner = d.OwnerIn(row.Kind, row.Key);
                var published = new PublishedDefinition(d.Kind, d.Key, appKey, d.Version
                    ?? row.Version, d.PayloadJson, hash, title) { Module = modules.ModuleOf(owner.Kind, owner.Key),
                    Model = owner.Kind == DefinitionSections.Model ? owner.Key : null };
                (d.Whole ? whole : held)[id] = new HeldDefinition(published, row.Kind, row.Key, row.AppKey, description) { OwnerKind = owner.Kind };
            }
        }
        return new DefinitionSectionIndex(held, whole, containers) { Pieces = pieces, Texts = texts };
    }

    public ModulePieces Pieces { get; private init; } = new();

    /// <summary>The engine texts the modules change (<c>settings.texts</c>), by key: English and Persian; the first module that names one wins.</summary>
    public IReadOnlyDictionary<string, (string? En, string? Fa)> Texts { get; private init; } = new Dictionary<string, (string?, string?)>();

    /// <summary>How many parts there are.</summary>
    public int Count => _held.Count;

    public IEnumerable<HeldDefinition> All => _held.Values;

    /// <summary>The part (<paramref name="kind"/>, <paramref name="key"/>) and the definition that holds it, or null.</summary>
    public HeldDefinition? Find(string kind, string key, string appKey = "core") => _held.GetValueOrDefault((appKey, kind, key));

    /// <summary>All that the editor lists: the parts, and the definitions inside others that say nothing of themselves.</summary>
    public IEnumerable<HeldDefinition> Named => _held.Values.Concat(_whole.Values);

    /// <summary>What the editor finds under a name: a part, or a definition inside another that says nothing of itself
    /// (<see cref="SectionedDefinition.Whole"/>).</summary>
    public HeldDefinition? Holder(string kind, string key, string appKey = "core") => Find(kind, key, appKey) ?? _whole.GetValueOrDefault((appKey, kind, key));

    /// <summary>The definitions of a kind that stand in a definition of another name, for the lists of the editor.</summary>
    public IReadOnlyList<HeldDefinition> HeldOf(string kind, string appKey)
        => Named.Where(h => !h.SameRow && h.Definition.Kind == kind && h.Definition.AppKey == appKey).ToList();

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

    private static JsonObject? Payload(StoredContainer row)
    {
        try { return JsonNode.Parse(row.PayloadJson) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>The parts of each row, read once: a publish changes one row, and the others give what they gave as long as the pieces of the modules and the
    /// engine texts are the same.</summary>
    private sealed class ExpandedRows(ModulePieces pieces)
    {
        private const int Most = 2000;   // a few times all definitions; then it starts again
        private static readonly ConcurrentDictionary<(string Basis, string Kind, string Key, string Payload), List<(SectionedDefinition Part, string Hash)>> Known = new();
        private readonly string _basis = $"{pieces.Basis()} {DefaultTexts.Revision}";

        /// <summary>The parts of the row with the hash of each; null when it is no JSON object.</summary>
        public List<(SectionedDefinition Part, string Hash)>? Of(StoredContainer row)
        {
            var id = (_basis, row.Kind, row.Key, row.PayloadJson);
            if (Known.TryGetValue(id, out var known)) return known;
            if (Payload(row) is not { } payload) return null;
            if (Known.Count >= Most) Known.Clear();
            var parts = DefinitionSections.Expand(row.Kind, row.Key, payload, pieces).Definitions;
            return Known[id] = parts.Concat(NestedDefinitions.WithoutHead(row.Kind, payload, parts)).Select(d => (d, Hash(d.PayloadJson))).ToList();
        }

        private static string Hash(string payloadJson) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();
    }
}
